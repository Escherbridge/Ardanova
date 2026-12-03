namespace ArdaNova.Application.Tests.Flows;

using System.Net;
using System.Text.Json;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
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
using Microsoft.Extensions.Logging;
using Npgsql;
using Npgsql.NameTranslation;

/// <summary>
/// Connecting an AZOA account the member already owns: begin with no bound account, then confirm the one-time code from the
/// member's own return. Real Postgres members, real gateway and services; only the node's HTTP edge is faked.
/// </summary>
[Trait("Category", "Database")]
public sealed class AzoaAccountLinkFlowTests : IAsyncLifetime
{
    private const string MemberA = "member-a";
    private const string MemberB = "member-b";
    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _source;

    public async Task InitializeAsync()
    {
        if (PostgresTestServer.ConnectionString is not { } server) return;
        var connection = new NpgsqlConnectionStringBuilder(server)
            { Database = "ardanova_sot_link_" + Guid.NewGuid().ToString("N")[..10] };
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
        db.Users.Add(Member(MemberA, "Ada Lovelace"));
        db.Users.Add(Member(MemberB, "Bea Babbage"));
        var unverified = Member("unverified", "Una Verified");
        unverified.emailVerified = null;
        db.Users.Add(unverified);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (_options is null) return;
        await using (var db = new ArdaNovaDbContext(_options)) await db.Database.EnsureDeletedAsync();
        if (_source is not null) await _source.DisposeAsync();
    }

    // -- begin: no bound account ---------------------------------------------------------------------------------

    [PostgresFact]
    public async Task Begin_ForAMemberWithNoAzoaAccountBound_ProvisionsTheChild_SendsTheLabel_AndBindsNothing()
    {
        var rig = Rig();
        await SetName(MemberA, "  Ada \u0007 Lovelace\n");

        var begin = await rig.Handoff.BeginAsync(MemberA, null);

        begin.IsSuccess.Should().BeTrue(begin.Error);
        var created = rig.Node.Calls.Single(call => call.Method == HttpMethod.Post && call.Path.EndsWith("/handoff"));
        using var sent = JsonDocument.Parse(created.Body!);
        sent.RootElement.GetProperty("memberLabel").GetString().Should().Be("Ada Lovelace");
        sent.RootElement.GetProperty("returnUrl").GetString().Should().EndWith("/portfolio/withdraw");
        rig.Node.Calls.Should().Contain(call => call.Method == HttpMethod.Put && call.Subject == MemberA, "the child is converged first");
        begin.Value!.TargetUserId.Should().Be(rig.Node[MemberA].ChildId);
        (await ReadUser(MemberA)).azoaAvatarId.Should().BeNull("a handoff alone binds nothing");
        (await rig.Handoff.ReadAsync(MemberA, begin.Value.RequestId)).IsSuccess.Should().BeTrue();
        (await rig.Handoff.ReadAsync(MemberB, begin.Value.RequestId)).Type.Should().Be(ResultType.NotFound);
    }

    [PostgresTheory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("<>&\"")]
    public async Task Begin_WithNoUsableName_SendsNoLabel(string? name)
    {
        var rig = Rig();
        await SetName(MemberA, name);

        var begin = await rig.Handoff.BeginAsync(MemberA, null);

        begin.IsSuccess.Should().BeTrue(begin.Error);
        using var sent = JsonDocument.Parse(rig.Node.Calls.Single(call => call.Path.EndsWith("/handoff") && call.Method == HttpMethod.Post).Body!);
        sent.RootElement.TryGetProperty("memberLabel", out _).Should().BeFalse();
    }

    [PostgresFact]
    public async Task Begin_WithALongName_SendsALabelOfAtMostEightyCharacters()
    {
        var rig = Rig();
        await SetName(MemberA, string.Join(' ', Enumerable.Repeat("Lovelace", 30)));

        await rig.Handoff.BeginAsync(MemberA, null);

        using var sent = JsonDocument.Parse(rig.Node.Calls.Single(call => call.Path.EndsWith("/handoff") && call.Method == HttpMethod.Post).Body!);
        sent.RootElement.GetProperty("memberLabel").GetString()!.Length.Should().BeInRange(1, 80);
    }

    // -- confirm: the signed-in member, the node's code ----------------------------------------------------------

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Confirm_FromTheMembersOwnReturn_LinksAndBindsThePersonsAccount(bool childAlreadyBound)
    {
        var rig = Rig();
        var person = Guid.NewGuid().ToString();
        rig.Node.Add(MemberA); // the child the handoff provisioned
        if (childAlreadyBound) await SetAvatar(MemberA, rig.Node[MemberA].ChildId); // an earlier status read bound the child
        var code = rig.Node.PersonApproves(MemberA, person);

        var result = await rig.Link.ConfirmAsync(MemberA, code);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.Linked.Should().BeTrue();
        result.Value.AlreadyLinked.Should().BeFalse();
        result.Value.Status!.Ownership.Should().Be("claimed");
        (await ReadUser(MemberA)).azoaAvatarId.Should().Be(person);
        rig.Node.Confirms.Should().ContainSingle().Which.Subject.Should().Be(MemberA);
    }

    [PostgresFact]
    public async Task ACodeMintedForAnotherMember_LinksNothingToEitherMember()
    {
        var rig = Rig();
        var personOfA = Guid.NewGuid().ToString();
        await rig.Handoff.BeginAsync(MemberA, null);
        await rig.Handoff.BeginAsync(MemberB, null);
        var codeForA = rig.Node.PersonApproves(MemberA, personOfA);

        // B is signed in and posts the code A's browser carried back (a phished or leaked link).
        var attack = await rig.Link.ConfirmAsync(MemberB, codeForA);

        attack.IsSuccess.Should().BeFalse();
        attack.Code.Should().Be(AccountLinkCodes.CodeInvalid);
        rig.Node.Confirms.Should().ContainSingle().Which.Subject.Should().Be(MemberB, "ArdaNova sends the signed-in member's own id, never anyone else's");
        (await ReadUser(MemberB)).azoaAvatarId.Should().BeNull();
        (await ReadUser(MemberA)).azoaAvatarId.Should().BeNull();
        rig.Node[MemberA].PersonId.Should().BeNull();
        rig.Node[MemberB].PersonId.Should().BeNull();

        // A, the code's real owner, is unharmed and can still finish.
        (await rig.Link.ConfirmAsync(MemberA, codeForA)).IsSuccess.Should().BeTrue();
        (await ReadUser(MemberA)).azoaAvatarId.Should().Be(personOfA);
        (await ReadUser(MemberB)).azoaAvatarId.Should().BeNull();
    }

    [PostgresFact]
    public async Task ReplayingTheSameCode_IsSuccess_WithoutAskingTheNodeAgain()
    {
        var rig = Rig();
        var person = Guid.NewGuid().ToString();
        await rig.Handoff.BeginAsync(MemberA, null);
        var code = rig.Node.PersonApproves(MemberA, person);
        await rig.Link.ConfirmAsync(MemberA, code);

        var replay = await rig.Link.ConfirmAsync(MemberA, code);

        replay.IsSuccess.Should().BeTrue(replay.Error);
        replay.Value!.AlreadyLinked.Should().BeTrue();
        rig.Node.Confirms.Should().HaveCount(1);
        (await ReadUser(MemberA)).azoaAvatarId.Should().Be(person);
    }

    [PostgresTheory]
    [InlineData("LINK_CODE_INVALID", 409, AccountLinkCodes.CodeInvalid)]
    [InlineData("CUSTODIAL_STATE_PRESENT", 409, AccountLinkCodes.CustodialStatePresent)]
    [InlineData("OPERATOR_NOT_LINKABLE", 409, AccountLinkCodes.OperatorNotLinkable)]
    [InlineData("SUBJECT_ALREADY_LINKED", 409, AccountLinkCodes.SubjectAlreadyLinked)]
    [InlineData("ACCOUNT_ALREADY_LINKED", 409, AccountLinkCodes.AccountAlreadyLinked)]
    [InlineData("ACCOUNT_NOT_LINKABLE", 409, AccountLinkCodes.AccountNotLinkable)]
    [InlineData("SOMETHING_NEW", 409, AccountLinkCodes.Refused)]
    [InlineData(null, 500, AccountLinkCodes.Unconfirmed)]
    [InlineData(null, 429, AccountLinkCodes.Busy)]
    public async Task EveryNodeRefusal_BecomesAStableCodeAndOurOwnSentence_AndBindsNothing(string? nodeCode, int status, string expected)
    {
        var rig = Rig();
        await rig.Handoff.BeginAsync(MemberA, null);
        rig.Node.ForceConfirm = true;
        rig.Node.ForcedConfirmCode = nodeCode;
        rig.Node.ForcedConfirmStatus = (HttpStatusCode)status;

        var result = await rig.Link.ConfirmAsync(MemberA, rig.Node.PersonApproves(MemberA, Guid.NewGuid().ToString()));

        result.IsSuccess.Should().BeFalse();
        result.Code.Should().Be(expected);
        result.Error.Should().Be(AccountLinkCodes.SentenceFor(expected)).And.NotContain("node-secret-detail");
        (await ReadUser(MemberA)).azoaAvatarId.Should().BeNull();
    }

    [PostgresFact]
    public async Task AMemberTiedToADifferentAccount_IsRefusedBeforeTheNodeLinksAnything()
    {
        var rig = Rig();
        rig.Node.Add(MemberA);
        var other = Guid.NewGuid().ToString();
        await SetAvatar(MemberA, other);

        var result = await rig.Link.ConfirmAsync(MemberA, rig.Node.PersonApproves(MemberA, Guid.NewGuid().ToString()));

        result.Code.Should().Be(AccountLinkCodes.BindingMismatch);
        rig.Node.Confirms.Should().BeEmpty("the node must never link what ArdaNova cannot bind");
        (await ReadUser(MemberA)).azoaAvatarId.Should().Be(other);
    }

    [PostgresFact]
    public async Task AnAccountAnotherMemberAlreadyHolds_IsRefusedAtTheUniqueBinding_NotBoundTwice()
    {
        var rig = Rig();
        var person = Guid.NewGuid().ToString();
        await using (var db = new ArdaNovaDbContext(_options!))
        {
            var legacy = Member("legacy", "Legacy");
            legacy.azoaAvatarId = person;
            db.Users.Add(legacy);
            await db.SaveChangesAsync();
        }

        await rig.Handoff.BeginAsync(MemberA, null);
        var result = await rig.Link.ConfirmAsync(MemberA, rig.Node.PersonApproves(MemberA, person));

        result.IsSuccess.Should().BeFalse();
        result.Code.Should().Be(AccountLinkCodes.AccountAlreadyLinked);
        (await ReadUser(MemberA)).azoaAvatarId.Should().BeNull();
        (await ReadUser("legacy")).azoaAvatarId.Should().Be(person);
    }

    [PostgresFact]
    public async Task RetryAfterAFailedReRead_CompletesTheLink_AndTheMemberIsNeverLockedOut()
    {
        var rig = Rig();
        rig.Node.Add(MemberA);
        await SetAvatar(MemberA, rig.Node[MemberA].ChildId); // bound to the provisioned child
        var person = Guid.NewGuid().ToString();
        var code = rig.Node.PersonApproves(MemberA, person);
        rig.Node.FailStatusWhenLinked = true;

        var first = await rig.Link.ConfirmAsync(MemberA, code);
        rig.Node.FailStatusWhenLinked = false;
        var retry = await rig.Link.ConfirmAsync(MemberA, code);

        first.Code.Should().Be(AccountLinkCodes.Unconfirmed);
        (await ReadUser(MemberA)).azoaAvatarId.Should().Be(person);
        retry.IsSuccess.Should().BeTrue(retry.Error);
        retry.Value!.AlreadyLinked.Should().BeTrue();
        rig.Node.Confirms.Should().HaveCount(1, "the retry finishes from the node's state and never confirms twice");
    }

    [PostgresFact]
    public async Task RetryAfterAFailedSave_CompletesTheLink()
    {
        var rig = Rig(failFirstSave: true);
        rig.Node.Add(MemberA);
        await SetAvatar(MemberA, rig.Node[MemberA].ChildId);
        var person = Guid.NewGuid().ToString();
        var code = rig.Node.PersonApproves(MemberA, person);

        var first = await rig.Link.ConfirmAsync(MemberA, code);
        var retry = await rig.Link.ConfirmAsync(MemberA, code);

        first.Code.Should().Be(AccountLinkCodes.Unconfirmed);
        retry.IsSuccess.Should().BeTrue(retry.Error);
        (await ReadUser(MemberA)).azoaAvatarId.Should().Be(person);
        rig.Node.Confirms.Should().HaveCount(1);
    }

    [PostgresTheory]
    [InlineData("HANDOFF_EXPIRED")]
    [InlineData("HANDOFF_TOO_OLD")]
    [InlineData("HANDOFF_NOT_PENDING")]
    [InlineData("REAUTH_REQUIRED")]
    [InlineData("LINK_CONFLICT")]
    public async Task TheNodesExpiredOrChangedRefusals_AllSayStartAgain(string nodeCode)
    {
        var rig = Rig();
        await rig.Handoff.BeginAsync(MemberA, null);
        rig.Node.ForceConfirm = true;
        rig.Node.ForcedConfirmCode = nodeCode;

        var result = await rig.Link.ConfirmAsync(MemberA, rig.Node.PersonApproves(MemberA, Guid.NewGuid().ToString()));

        result.Code.Should().Be(AccountLinkCodes.Expired);
        result.Error.Should().Be(AccountLinkCodes.SentenceFor(AccountLinkCodes.Expired));
    }

    [PostgresFact]
    public async Task UnverifiedEmail_IsRefusedBeforeAnyNodeCall()
    {
        var rig = Rig();

        var result = await rig.Link.ConfirmAsync("unverified", "LINKCODE-abcdef0123456789");

        result.Type.Should().Be(ResultType.Forbidden);
        result.Code.Should().Be(AccountLinkCodes.SetupRequired);
        rig.Node.Calls.Should().BeEmpty();
    }

    [PostgresTheory]
    [InlineData("false")]
    [InlineData(null)]
    public async Task SwitchedOff_RefusesWithoutCallingTheNode(string? enabled)
    {
        var rig = Rig(enabled);

        var result = await rig.Link.ConfirmAsync(MemberA, "LINKCODE-abcdef0123456789");

        result.Code.Should().Be(AccountLinkCodes.Unavailable);
        rig.Node.Calls.Should().BeEmpty();
    }

    [PostgresTheory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("two words")]
    public async Task ABlankOrMalformedCode_IsRefusedBeforeAnyNodeCall(string? code)
    {
        var rig = Rig();

        var result = await rig.Link.ConfirmAsync(MemberA, code);

        result.Type.Should().Be(ResultType.ValidationError);
        rig.Node.Calls.Should().BeEmpty();
    }

    [PostgresFact]
    public async Task TheCodeIsNeverLogged_NotOnSuccessAndNotOnRefusal()
    {
        var rig = Rig();
        await rig.Handoff.BeginAsync(MemberA, null);
        await rig.Handoff.BeginAsync(MemberB, null);
        var code = rig.Node.PersonApproves(MemberA, Guid.NewGuid().ToString());

        await rig.Link.ConfirmAsync(MemberB, code); // refused
        await rig.Link.ConfirmAsync(MemberA, code); // linked

        rig.Logs.Messages.Should().NotBeEmpty("the refusal is logged at the node edge");
        rig.Logs.Messages.Should().NotContain(message => message.Contains(code, StringComparison.Ordinal));
        rig.Logs.Messages.Should().Contain(message => message.Contains("LINK_CODE_INVALID"), "the refusal code itself is still logged");
    }

    // ---------------------------------------------------------------------------------------------------------

    private static User Member(string id, string? name) => new()
    {
        id = id, email = id + "@example.test", name = name, emailVerified = DateTime.UtcNow,
        createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow,
    };

    private async Task<User> ReadUser(string id)
    {
        await using var db = new ArdaNovaDbContext(_options!);
        return await db.Users.AsNoTracking().SingleAsync(u => u.id == id);
    }

    private async Task SetAvatar(string id, string avatar)
    {
        await using var db = new ArdaNovaDbContext(_options!);
        await db.Users.Where(u => u.id == id).ExecuteUpdateAsync(set => set.SetProperty(u => u.azoaAvatarId, avatar));
    }

    private async Task SetName(string id, string? name)
    {
        await using var db = new ArdaNovaDbContext(_options!);
        await db.Users.Where(u => u.id == id).ExecuteUpdateAsync(set => set.SetProperty(u => u.name, name));
    }

    private Rigging Rig(string? enabled = "true", bool failFirstSave = false)
    {
        var node = new FakeAzoaTenantNode();
        var logs = new CapturingLogs();
        var gateway = new AzoaCustodialAccountGateway(
            new AzoaCustodialNodeClient(new HttpClient(node) { BaseAddress = new Uri("https://node.example") }, logs.For<AzoaCustodialNodeClient>()),
            new FakeNodeHttpClientFactory(node), logs.For<AzoaCustodialAccountGateway>());
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Azoa:TenantId"] = FakeAzoaTenantNode.TenantId,
            ["Azoa:ClaimInvites:Enabled"] = enabled,
            ["Azoa:ClaimInvites:Delivery"] = "email",
            ["NEXTJS_URL"] = "https://app.example",
        }).Build();
        var context = new ArdaNovaDbContext(_options!);
        var users = new Repository<User>(context);
        IUnitOfWork unitOfWork = failFirstSave ? new FailsOnce(new UnitOfWork(context)) : new UnitOfWork(context);
        var accounts = new AzoaCustodialAccountService(users, unitOfWork, gateway, configuration);
        return new(node, logs,
            new AzoaAccountHandoffService(users, gateway, configuration),
            new AzoaAccountLinkService(users, unitOfWork, gateway, accounts, configuration));
    }

    /// <summary>A save that fails once with a non-unique database error, then behaves.</summary>
    private sealed class FailsOnce(IUnitOfWork inner) : IUnitOfWork
    {
        private bool _failed;

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (_failed) return inner.SaveChangesAsync(cancellationToken);
            _failed = true;
            throw new DbUpdateException("transient save failure");
        }

        public Task BeginTransactionAsync(CancellationToken cancellationToken = default) => inner.BeginTransactionAsync(cancellationToken);
        public Task CommitTransactionAsync(CancellationToken cancellationToken = default) => inner.CommitTransactionAsync(cancellationToken);
        public Task RollbackTransactionAsync(CancellationToken cancellationToken = default) => inner.RollbackTransactionAsync(cancellationToken);
        public void Dispose() => inner.Dispose();
        public void ClearTrackedChanges() => inner.ClearTrackedChanges();
        public void MarkPersisted(object entity, params string[] writtenProperties) => inner.MarkPersisted(entity, writtenProperties);
    }

    private sealed record Rigging(FakeAzoaTenantNode Node, CapturingLogs Logs, AzoaAccountHandoffService Handoff, AzoaAccountLinkService Link);

    /// <summary>Collects every formatted log message, with its exception text, so a test can prove what never reaches a log.</summary>
    private sealed class CapturingLogs
    {
        public List<string> Messages { get; } = [];

        public ILogger<T> For<T>() => new Capture<T>(Messages);

        private sealed class Capture<T>(List<string> sink) : ILogger<T>
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => sink.Add(formatter(state, exception) + exception);
        }
    }
}
