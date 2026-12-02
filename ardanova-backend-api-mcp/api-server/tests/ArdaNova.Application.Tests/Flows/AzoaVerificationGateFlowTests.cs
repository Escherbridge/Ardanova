namespace ArdaNova.Application.Tests.Flows;

using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Azoa;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Repositories;
using ArdaNova.Infrastructure.UnitOfWork;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Npgsql.NameTranslation;

/// <summary>
/// The AZOA verdict as the single source of truth: the tolerant reader, the value gate's test-verification re-check, the
/// cached display fields. Real Postgres members, real gateway/services; only the node's HTTP edge is faked.
/// </summary>
[Trait("Category", "Database")]
public sealed class AzoaVerificationGateFlowTests : IAsyncLifetime
{
    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _source;

    public async Task InitializeAsync()
    {
        if (PostgresTestServer.ConnectionString is not { } server) return;
        var connection = new NpgsqlConnectionStringBuilder(server)
            { Database = "ardanova_sot_gate_" + Guid.NewGuid().ToString("N")[..10] };
        var enums = typeof(PayoutStatus).Assembly.GetTypes()
            .Where(t => t.IsEnum && t.Namespace == "ArdaNova.Domain.Models.Enums").ToList();
        var translator = new NpgsqlNullNameTranslator();
        var builder = new NpgsqlDataSourceBuilder(connection.ConnectionString);
        foreach (var type in enums) builder.MapEnum(type, type.Name, translator);
        _source = builder.Build();
        _options = new DbContextOptionsBuilder<ArdaNovaDbContext>().UseNpgsql(_source, pg =>
        {
            foreach (var type in enums) pg.MapEnum(type, type.Name, "public", translator);
        }).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)).Options;
        await using var db = new ArdaNovaDbContext(_options);
        await db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        if (_options is null) return;
        await using (var db = new ArdaNovaDbContext(_options)) await db.Database.EnsureDeletedAsync();
        if (_source is not null) await _source.DisposeAsync();
    }

    // -- the gate: operator attestation stands only in a practice economy -----------------------------------------

    [PostgresTheory]
    [InlineData("add funds")]
    [InlineData("cash out")]
    public async Task AttestedVerdict_InAPracticeEconomy_OpensAddFundsAndCashOut(string action)
    {
        var rig = await Rig(practice: true, "member");
        rig.Node.Approve("member", FakeAzoaTenantNode.Verdict(source: "operator-attested", attestedInTestPosture: true));

        var result = await rig.Eligibility.RequireReadyAsync("member", action);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.IsTestVerification.Should().BeTrue();
        rig.Node.Calls.Should().NotContain(call => call.Path.EndsWith("business-verification"), "a practice economy never reads the business verdict");
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AttestedVerdict_OutsideAPracticeEconomy_IsRefusedAsTestVerification_EvenWhenTheNodeAlreadyDroppedIt(bool nodeStillHonoursIt)
    {
        var rig = await Rig(practice: false, "member");
        rig.Node.Approve("member", FakeAzoaTenantNode.Verdict(source: "operator-attested", attestedInTestPosture: true));
        if (!nodeStillHonoursIt)
        {
            // Real-value posture: the node reads the attestation as UNVERIFIED and not ready.
            var account = rig.Node["member"];
            account.KycStatus = "Unknown";
            account.KycReady = account.Ready = false;
            account.VerificationJson = FakeAzoaTenantNode.Verdict(status: "UNVERIFIED", source: "operator-attested", attestedInTestPosture: false);
        }

        var result = await rig.Eligibility.RequireReadyAsync("member", "cash out");

        result.Type.Should().Be(ResultType.Forbidden);
        result.Code.Should().Be(UpstreamFailureCodes.TestVerification).And.Be("TEST_VERIFICATION");
        result.Error.Should().Be(ValueEligibilityMessages.TestVerification);
    }

    // The real predicate over what the node reports, at the value-gate seam: a real testnet is practice, mainnet is not.
    [PostgresTheory]
    [InlineData("testnet", false)]
    [InlineData("devnet", false)]
    [InlineData("mainnet", true)]
    public async Task AttestedVerdict_OnALiveNode_StandsOnATestNetwork_AndIsRefusedOnMainnet(string network, bool refused)
    {
        var configured = EconomyModeResolution.Resolve(new AzoaSettings { Mode = "Simulated" }, "Azoa", false);
        var observed = new NodeChainObservation(true, network, true, network == "mainnet", true, null, "live");
        var report = new EconomyStateReport(EconomyState.Testnet, null, false, "test", configured, observed);
        var rig = await Rig(practice: false, "member", posture: new FixedVerificationPosture(EconomyStateVerificationPosture.IsPractice(report)));
        rig.Node.Approve("member", FakeAzoaTenantNode.Verdict(source: "operator-attested", attestedInTestPosture: true));

        var result = await rig.Eligibility.RequireReadyAsync("member", "add funds");

        if (refused)
            result.Code.Should().Be(UpstreamFailureCodes.TestVerification);
        else
            result.IsSuccess.Should().BeTrue(result.Error);
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VendorVerdict_OpensInBothPostures(bool practice)
    {
        var rig = await Rig(practice, "member");
        rig.Node.Approve("member", FakeAzoaTenantNode.Verdict());
        rig.Node.BusinessJson = """{"status":"APPROVED","verified":true,"source":"vendor","attestedInTestPosture":false}""";

        var result = await rig.Eligibility.RequireReadyAsync("member", "add funds");

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.IsTestVerification.Should().BeFalse();
        result.Value.VerificationSource.Should().Be("vendor");
    }

    [PostgresFact]
    public async Task MissingVerificationBlock_WithKycNotReady_IsRefusedAsUnfinishedSetup()
    {
        var rig = await Rig(practice: true, "member"); // a pending member: no verdict yet, so the node sends no block

        var result = await rig.Eligibility.RequireReadyAsync("member", "add funds");
        var status = await rig.Accounts.GetStatusAsync("member");

        result.Type.Should().Be(ResultType.Forbidden);
        result.Error.Should().Be(ValueEligibilityMessages.SetupIncomplete("add funds"));
        status.Value!.VerificationSource.Should().BeNull();
        status.Value.IsTestVerification.Should().BeFalse();
    }

    [PostgresTheory]
    [InlineData("""{"status":"APPROVED","level":"identity","source":"mystery","attestedInTestPosture":false}""")]
    [InlineData("\"APPROVED\"")]
    [InlineData("""{"status":"APPROVED","level":"identity","source":"vendor","verifiedAt":"not-a-date"}""")]
    [InlineData("""{"status":"APPROVED","level":"identity","source":"vendor","attestedInTestPosture":"yes"}""")]
    [InlineData("""{"status":"MAYBE","source":"vendor"}""")]
    [InlineData("""{"level":"identity"}""")]
    public async Task UnknownSourceOrMalformedBlock_IsRefusedInEveryPosture_NeverReadAsReady(string block)
    {
        foreach (var practice in new[] { true, false })
        {
            var rig = await Rig(practice, practice ? "member-practice" : "member-real");
            var subject = practice ? "member-practice" : "member-real";
            rig.Node.Approve(subject, block); // the node says ready:true; the block is what must stop it

            var result = await rig.Eligibility.RequireReadyAsync(subject, "add funds");

            result.IsSuccess.Should().BeFalse($"practice={practice}");
            result.Type.Should().Be(ResultType.Conflict, "an unreadable verdict is 'could not confirm', not a pass");
        }
    }

    [PostgresFact]
    public async Task APostureThatCannotBeRead_IsNotPractice_SoAnAttestedVerdictIsRefused()
    {
        var rig = await Rig(practice: true, "member", posture: new ThrowingPosture());
        rig.Node.Approve("member", FakeAzoaTenantNode.Verdict(source: "operator-attested", attestedInTestPosture: true));

        var result = await rig.Eligibility.RequireReadyAsync("member", "add funds");

        result.Type.Should().Be(ResultType.Forbidden);
        result.Code.Should().Be(UpstreamFailureCodes.TestVerification);
    }

    [PostgresFact]
    public async Task AttestedVerdictReportedReadyWithoutBeingHonoured_IsARefusedContradiction()
    {
        var rig = await Rig(practice: true, "member");
        rig.Node.Approve("member", FakeAzoaTenantNode.Verdict(source: "operator-attested", attestedInTestPosture: false));

        var result = await rig.Eligibility.RequireReadyAsync("member", "add funds");

        result.IsSuccess.Should().BeFalse();
        result.Type.Should().Be(ResultType.Conflict);
    }

    // -- KYB: the tenant's own verdict follows the same rule ------------------------------------------------------

    [PostgresFact]
    public async Task AttestedBusinessVerification_OutsideAPracticeEconomy_IsRefused_ButStandsInPractice()
    {
        var real = await Rig(practice: false, "member");
        real.Node.Approve("member", FakeAzoaTenantNode.Verdict());
        real.Node.BusinessJson = FakeAzoaTenantNode.LiveBusinessVerification;
        var practice = await Rig(practice: true, "member-practice");
        practice.Node.Approve("member-practice", FakeAzoaTenantNode.Verdict());
        practice.Node.BusinessJson = FakeAzoaTenantNode.LiveBusinessVerification;

        var refused = await real.Eligibility.RequireReadyAsync("member", "add funds");
        var allowed = await practice.Eligibility.RequireReadyAsync("member-practice", "add funds");

        refused.Type.Should().Be(ResultType.Forbidden);
        refused.Code.Should().Be(UpstreamFailureCodes.TestVerification);
        refused.Error.Should().Be(ValueEligibilityMessages.TestBusinessVerification);
        allowed.IsSuccess.Should().BeTrue(allowed.Error);
    }

    [PostgresTheory]
    [InlineData("""{"status":"APPROVED","verified":false,"source":"vendor"}""")]
    [InlineData("""{"status":"PENDING","verified":true,"source":"vendor"}""")]
    [InlineData("""{"status":"APPROVED","verified":true,"source":"vendor","expiresAt":"2020-01-01T00:00:00+00:00"}""")]
    public async Task ABusinessThatIsNotVerifiedApprovedAndCurrent_IsRefusedAsKybRequired_BeforeProvenanceIsConsidered(string business)
    {
        var rig = await Rig(practice: false, "member");
        rig.Node.Approve("member", FakeAzoaTenantNode.Verdict());
        rig.Node.BusinessJson = business;

        var result = await rig.Eligibility.RequireReadyAsync("member", "add funds");

        result.Type.Should().Be(ResultType.Forbidden);
        result.Code.Should().Be(UpstreamFailureCodes.KybRequired);
        result.Error.Should().Be(ValueEligibilityMessages.BusinessNotVerified);
    }

    [PostgresFact]
    public async Task AReadyStatusWithNoVerificationBlock_IsNotConfirmable_OutsidePractice_ButStandsInPractice()
    {
        var real = await Rig(practice: false, "member");
        real.Node.Approve("member", null);
        real.Node.BusinessJson = """{"status":"APPROVED","verified":true,"source":"vendor"}""";
        var practice = await Rig(practice: true, "member-practice");
        practice.Node.Approve("member-practice", null);

        var refused = await real.Eligibility.RequireReadyAsync("member", "add funds");
        var allowed = await practice.Eligibility.RequireReadyAsync("member-practice", "add funds");

        refused.Type.Should().Be(ResultType.Conflict);
        refused.Error.Should().Be(ValueEligibilityMessages.ServiceUnavailable);
        allowed.IsSuccess.Should().BeTrue(allowed.Error);
    }

    [PostgresTheory]
    [InlineData("operator-attested", false, true, "TEST_VERIFICATION")]
    [InlineData("operator-attested", true, false, null)]
    [InlineData("vendor", false, false, null)]
    [InlineData(null, false, true, "CONFLICT")]
    public async Task TheMembershipCredentialGate_AppliesTheSameProvenanceRuleAsTheValueGate(
        string? source, bool practice, bool refused, string? expected)
    {
        var rig = await Rig(practice, "member");
        rig.Node.Approve("member", source is null ? null : FakeAzoaTenantNode.Verdict(source: source, attestedInTestPosture: source != "vendor"));
        await using var context = new ArdaNovaDbContext(_options!);
        var gate = new KycGateService(new Repository<User>(context), rig.Accounts, new FixedVerificationPosture(practice));

        var result = await gate.RequireProAsync("member");

        result.IsSuccess.Should().Be(!refused);
        if (expected == "TEST_VERIFICATION") result.Code.Should().Be(UpstreamFailureCodes.TestVerification);
        if (expected == "CONFLICT") result.Type.Should().Be(ResultType.Conflict);
    }

    [PostgresTheory]
    [InlineData("""{"status":"APPROVED","verified":true,"source":"somewhere-else"}""")]
    [InlineData("""{"status":"APPROVED","verified":true}""")]
    [InlineData("""{"status":"APPROVED","source":"vendor"}""")]
    [InlineData("null")]
    [InlineData(null)]
    public async Task UnreadableOrUnknownBusinessVerification_OutsideAPracticeEconomy_FailsClosed(string? business)
    {
        var rig = await Rig(practice: false, "member");
        rig.Node.Approve("member", FakeAzoaTenantNode.Verdict());
        rig.Node.BusinessJson = business;

        var result = await rig.Eligibility.RequireReadyAsync("member", "add funds");

        result.IsSuccess.Should().BeFalse();
        result.Type.Should().Be(ResultType.Conflict);
        result.Error.Should().Be(ValueEligibilityMessages.ServiceUnavailable);
    }

    // -- the member's status read: provenance, cache age, stale -------------------------------------------------------

    [PostgresFact]
    public async Task StatusRead_ExposesSourceVerifiedAtCheckedAtAndTheTestLabel_AndStampsTheCacheOnce()
    {
        var rig = await Rig(practice: true, "member");
        rig.Node.Approve("member", FakeAzoaTenantNode.Verdict(source: "operator-attested", attestedInTestPosture: true));
        var before = DateTimeOffset.UtcNow;

        var status = (await rig.Accounts.GetStatusAsync("member")).Value!;
        var stamped = (await ReadUser("member")).azoaStatusCheckedAt;
        await rig.Accounts.GetStatusAsync("member");

        status.VerificationSource.Should().Be("operator-attested");
        status.VerifiedAt.Should().Be(DateTimeOffset.Parse("2026-12-01T09:00:00+00:00"));
        status.IsTestVerification.Should().BeTrue();
        status.Stale.Should().BeFalse();
        status.CheckedAt.Should().BeOnOrAfter(before.AddSeconds(-1));
        stamped.Should().NotBeNull();
        (await ReadUser("member")).azoaStatusCheckedAt.Should().Be(stamped, "a busy gate must not rewrite the member row on every read");
    }

    [PostgresTheory]
    [InlineData(11, null, true)]
    [InlineData(2, null, false)]
    [InlineData(2, "1", true)]
    public async Task NodeUnreachable_DisplayShowsTheLastKnownReadAndMarksItStaleByAge_ButTheValueGateStaysClosed(
        int minutesAgo, string? staleAfterMinutes, bool expectedStale)
    {
        var rig = await Rig(practice: true, "member", staleAfterMinutes: staleAfterMinutes);
        rig.Node.Approve("member", FakeAzoaTenantNode.Verdict());
        await SetCheckedAt("member", DateTime.UtcNow.AddMinutes(-minutesAgo));
        rig.Node.Down = true;

        var display = await rig.Accounts.GetDisplayStatusAsync("member");
        var gate = await rig.Eligibility.RequireReadyAsync("member", "add funds");

        display.IsSuccess.Should().BeTrue(display.Error);
        display.Value!.Stale.Should().Be(expectedStale);
        display.Value.Ready.Should().BeFalse("the last known state is never a readiness answer");
        display.Value.CheckedAt!.Value.UtcDateTime.Should().BeCloseTo(DateTime.UtcNow.AddMinutes(-minutesAgo), TimeSpan.FromSeconds(5));
        gate.Type.Should().Be(ResultType.Conflict);
    }

    [PostgresFact]
    public async Task NodeUnreachable_WithNeverAReadOnRecord_IsAnHonestFailure_NotAMadeUpStatus()
    {
        var rig = await Rig(practice: true, "member");
        rig.Node.Down = true;

        var display = await rig.Accounts.GetDisplayStatusAsync("member");

        display.IsSuccess.Should().BeFalse();
    }

    // -- verificationLevel stays a display cache ---------------------------------------------------------------

    [PostgresTheory]
    [InlineData(true, VerificationLevel.PRO)]
    [InlineData(false, VerificationLevel.ANONYMOUS)]
    public async Task AnAttestedApproval_PromotesTheDisplayLevelOnlyWhileTheNodeHonoursIt(bool honoured, VerificationLevel expected)
    {
        var rig = await Rig(practice: true, "member");
        var account = rig.Node["member"];
        account.KycStatus = "Approved";
        account.KycReady = account.Ready = honoured;
        account.VerificationJson = FakeAzoaTenantNode.Verdict(source: "operator-attested", attestedInTestPosture: honoured);

        await rig.Accounts.GetStatusAsync("member");

        (await ReadUser("member")).verificationLevel.Should().Be(expected);
    }

    // ---------------------------------------------------------------------------------------------------------

    private async Task<User> ReadUser(string id)
    {
        await using var db = new ArdaNovaDbContext(_options!);
        return await db.Users.AsNoTracking().SingleAsync(u => u.id == id);
    }

    private async Task SetCheckedAt(string id, DateTime at)
    {
        await using var db = new ArdaNovaDbContext(_options!);
        await db.Users.Where(u => u.id == id).ExecuteUpdateAsync(set => set.SetProperty(u => u.azoaStatusCheckedAt, at));
    }

    private async Task<Rigging> Rig(bool practice, string member, string? staleAfterMinutes = null, IAzoaVerificationPosture? posture = null)
    {
        await using (var db = new ArdaNovaDbContext(_options!))
        {
            db.Users.Add(new User
            {
                id = member, email = member + "@example.test", emailVerified = DateTime.UtcNow,
                createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var node = new FakeAzoaTenantNode();
        node.Add(member);
        var gateway = new AzoaCustodialAccountGateway(
            new AzoaCustodialNodeClient(new HttpClient(node) { BaseAddress = new Uri("https://node.example") }, NullLogger<AzoaCustodialNodeClient>.Instance),
            new FakeNodeHttpClientFactory(node));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Azoa:TenantId"] = FakeAzoaTenantNode.TenantId,
            ["Azoa:StatusStaleAfterMinutes"] = staleAfterMinutes,
        }).Build();
        var context = new ArdaNovaDbContext(_options!);
        var accounts = new AzoaCustodialAccountService(new Repository<User>(context), new UnitOfWork(context), gateway, configuration);
        var eligibility = new AzoaValueEligibilityService(accounts, posture ?? new FixedVerificationPosture(practice), NullLogger<AzoaValueEligibilityService>.Instance);
        return new(node, accounts, eligibility);
    }

    private sealed class ThrowingPosture : IAzoaVerificationPosture
    {
        public Task<bool> IsPracticeEconomyAsync(CancellationToken ct = default) => throw new HttpRequestException("economy unreadable");
    }

    private sealed record Rigging(FakeAzoaTenantNode Node, AzoaCustodialAccountService Accounts, AzoaValueEligibilityService Eligibility);
}
