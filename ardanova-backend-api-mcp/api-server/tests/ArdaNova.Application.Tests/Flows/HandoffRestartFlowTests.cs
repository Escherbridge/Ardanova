namespace ArdaNova.Application.Tests.Flows;

using System.Net;
using System.Text;
using System.Text.Json;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Infrastructure.Azoa;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Npgsql.NameTranslation;

/// <summary>Account handoff restart flows: real Postgres users, real gateway and node client, AZOA faked at the HTTP edge.</summary>
[Trait("Category", "Database")]
public sealed class HandoffRestartFlowTests : IAsyncLifetime
{
    private const string Origin = "https://app.example";
    private readonly string _avatarA = Guid.NewGuid().ToString();
    private readonly string _avatarB = Guid.NewGuid().ToString();
    private readonly string _avatarQa = Guid.NewGuid().ToString();
    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _source;

    public async Task InitializeAsync()
    {
        if (PostgresTestServer.ConnectionString is not { } server) return;
        var connection = new NpgsqlConnectionStringBuilder(server)
            { Database = "ardanova_w2_handoff_" + Guid.NewGuid().ToString("N")[..10] };
        var enums = typeof(ArdaNova.Domain.Models.Enums.PayoutStatus).Assembly.GetTypes()
            .Where(t => t.IsEnum && t.Namespace == "ArdaNova.Domain.Models.Enums").ToList();
        var translator = new NpgsqlNullNameTranslator();
        var builder = new NpgsqlDataSourceBuilder(connection.ConnectionString);
        foreach (var type in enums) builder.MapEnum(type, type.Name, translator);
        _source = builder.Build();
        _options = new DbContextOptionsBuilder<ArdaNovaDbContext>().UseNpgsql(_source, pg =>
        {
            foreach (var type in enums) pg.MapEnum(type, type.Name, "public", translator);
        }).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)).Options;
        await using var db = NewContext();
        await db.Database.EnsureCreatedAsync();
        db.Users.Add(Member("a", _avatarA));
        db.Users.Add(Member("b", _avatarB));
        db.Users.Add(Member("qa-amara", _avatarQa));
        db.Users.Add(Member("fresh", null));
        var unverified = Member("unverified", Guid.NewGuid().ToString());
        unverified.emailVerified = null;
        db.Users.Add(unverified);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (_options is null) return;
        await using (var db = NewContext()) await db.Database.EnsureDeletedAsync();
        if (_source is not null) await _source.DisposeAsync();
    }

    [PostgresFact]
    public async Task IfAzoaEverReplaysKeys_BeginTwiceResumesTheSameHandoff()
    {
        var rig = Rig(replayKeys: true);
        var first = await rig.Service.BeginAsync("a", null);
        var second = await rig.Service.BeginAsync("a", null);
        first.IsSuccess.Should().BeTrue(first.Error);
        second.Value!.RequestId.Should().Be(first.Value!.RequestId);
        rig.Azoa.Created.Should().Be(1);
        rig.Azoa.CreateKeys.Distinct().Should().HaveCount(1);
    }

    [PostgresFact]
    public async Task IfAzoaEverReplaysKeys_ExpiredHandoffRestartsWithANewKeyAndARetryReusesIt()
    {
        var rig = Rig(delivery: "email", replayKeys: true);
        var first = (await rig.Service.BeginAsync("a", null)).Value!;
        rig.Clock.Advance(TimeSpan.FromHours(2));
        var restarted = await rig.Service.BeginAsync("a", null);
        var retried = await rig.Service.BeginAsync("a", null);
        restarted.IsSuccess.Should().BeTrue(restarted.Error);
        restarted.Value!.RequestId.Should().NotBe(first.RequestId);
        restarted.Value.Delivery.Should().Be("email");
        retried.Value!.RequestId.Should().Be(restarted.Value.RequestId);
        rig.Azoa.Created.Should().Be(2);
        rig.Azoa.CreateKeys.Distinct().Should().HaveCount(2);
    }

    [PostgresFact]
    public async Task DeclinedHandoffRestartsAndAResendOfTheDeclinedOneDoesToo()
    {
        var rig = Rig();
        var first = (await rig.Service.BeginAsync("a", null)).Value!;
        rig.Azoa.SetStatus(first.RequestId, "declined");
        var viaBegin = (await rig.Service.BeginAsync("a", null)).Value!;
        viaBegin.RequestId.Should().NotBe(first.RequestId);
        viaBegin.Status.Should().Be("pending");
        rig.Azoa.SetStatus(viaBegin.RequestId, "declined");
        var viaResend = await rig.Service.BeginAsync("a", viaBegin.RequestId);
        viaResend.IsSuccess.Should().BeTrue(viaResend.Error);
        viaResend.Value!.RequestId.Should().NotBe(viaBegin.RequestId).And.NotBe(first.RequestId);
        rig.Azoa.ResendCalls.Should().Be(0);
    }

    [PostgresFact]
    public async Task IfAzoaEverReplaysKeys_InFlightApprovingHandoffIsNotRestartedEvenPastItsDeadline()
    {
        var rig = Rig(replayKeys: true);
        var first = (await rig.Service.BeginAsync("a", null)).Value!;
        rig.Azoa.SetStatus(first.RequestId, "approving");
        rig.Clock.Advance(TimeSpan.FromHours(2));
        (await rig.Service.BeginAsync("a", null)).Value!.RequestId.Should().Be(first.RequestId);
        rig.Azoa.Created.Should().Be(1);
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnotherMembersReferenceIsRefused(bool azoaLeaksAcrossMembers)
    {
        var rig = Rig(leaky: azoaLeaksAcrossMembers);
        var mine = (await rig.Service.BeginAsync("a", null)).Value!;
        var read = await rig.Service.ReadAsync("b", mine.RequestId);
        var resend = await rig.Service.BeginAsync("b", mine.RequestId);
        read.Type.Should().Be(ResultType.NotFound);
        resend.Type.Should().Be(ResultType.NotFound);
        rig.Azoa.ResendCalls.Should().Be(0);
        (await rig.Service.ReadAsync("a", mine.RequestId)).IsSuccess.Should().BeTrue();
    }

    [PostgresFact]
    public async Task ReturnReplayedAfterCompletionHasNoEffect()
    {
        var rig = Rig();
        var first = (await rig.Service.BeginAsync("a", null)).Value!;
        rig.Azoa.SetStatus(first.RequestId, "approved");
        var postsBefore = rig.Azoa.Posts;
        var one = await rig.Service.ReadAsync("a", first.RequestId);
        var two = await rig.Service.ReadAsync("a", first.RequestId);
        one.Value!.Status.Should().Be("approved");
        two.Value!.Status.Should().Be("approved");
        rig.Azoa.Posts.Should().Be(postsBefore);
        await using var db = NewContext();
        (await db.Users.AsNoTracking().SingleAsync(u => u.id == "a")).azoaAvatarId.Should().Be(_avatarA);
    }

    [PostgresTheory]
    [InlineData("false")]
    [InlineData("yes")]
    [InlineData(null)]
    public async Task SwitchedOffRefusesWithoutCallingAzoa(string? value)
    {
        var rig = Rig(enabled: value);
        var begin = await rig.Service.BeginAsync("a", null);
        var read = await rig.Service.ReadAsync("a", Guid.NewGuid().ToString());
        begin.Type.Should().Be(ResultType.Conflict);
        read.Type.Should().Be(ResultType.Conflict);
        rig.Azoa.Calls.Should().Be(0);
    }

    [PostgresFact]
    public async Task IfAzoaEverReplaysKeys_ThirtyExpiredAttemptsNeverLockTheMemberOutAndTheWalkIsBounded()
    {
        var rig = Rig(replayKeys: true);
        string? latest = null;
        var seen = new HashSet<string>();
        for (var attempt = 0; attempt < 30; attempt++)
        {
            rig.Clock.Advance(TimeSpan.FromHours(2));
            var before = rig.Azoa.Calls;
            var result = await rig.Service.BeginAsync("a", latest);
            result.IsSuccess.Should().BeTrue($"attempt {attempt}: {result.Error}");
            (rig.Azoa.Calls - before).Should().BeLessThanOrEqualTo(10);
            seen.Add(result.Value!.RequestId).Should().BeTrue("each restart is a new handoff");
            latest = result.Value.RequestId;
        }
        // The page: a bare first click, then it carries the id it got; the walk bound means a few requests, never a dead end.
        rig.Clock.Advance(TimeSpan.FromHours(2));
        string? carried = null;
        AccountHandoff? reached = null;
        var requests = 0;
        for (; requests < 5; requests++)
        {
            var callsBefore = rig.Azoa.Calls;
            var step = await rig.Service.BeginAsync("a", carried);
            step.IsSuccess.Should().BeTrue(step.Error);
            (rig.Azoa.Calls - callsBefore).Should().BeLessThanOrEqualTo(20);
            reached = step.Value!;
            carried = reached.RequestId;
            if (reached.Status == "pending" && reached.ExpiresAt > rig.Clock.GetUtcNow()) break;
        }
        reached!.ExpiresAt.Should().BeAfter(rig.Clock.GetUtcNow());
        requests.Should().BeLessThanOrEqualTo(4);
        seen.Should().NotContain(reached.RequestId);
    }

    // The default fake is the real node: AZOA ignores Idempotency-Key (MemberHandoffService.cs:62-68), so every
    // create mints a new handoff and older pending ones stay pending (SurrealMemberHandoffStore.cs:44-45).
    [PostgresFact]
    public async Task RealAzoa_TwoBareBeginsMakeTwoHandoffs_WhichIsWhyThePageSendsItsSavedId()
    {
        var rig = Rig();
        var first = (await rig.Service.BeginAsync("a", null)).Value!;
        var second = (await rig.Service.BeginAsync("a", null)).Value!;
        second.RequestId.Should().NotBe(first.RequestId);
        rig.Azoa.Created.Should().Be(2);
    }

    [PostgresFact]
    public async Task RealAzoa_IdCarryingBeginOnALiveHandoffResumesItAndCreatesNothing()
    {
        var rig = Rig();
        var first = (await rig.Service.BeginAsync("a", null)).Value!;
        var again = await rig.Service.BeginAsync("a", first.RequestId);
        again.Value!.RequestId.Should().Be(first.RequestId);
        rig.Azoa.Created.Should().Be(1);
        rig.Azoa.ResendCalls.Should().Be(1);
    }

    [PostgresFact]
    public async Task RealAzoa_IdCarryingBeginOnADeadHandoffCreatesExactlyOneNew()
    {
        var rig = Rig();
        var first = (await rig.Service.BeginAsync("a", null)).Value!;
        rig.Clock.Advance(TimeSpan.FromHours(2));
        var restarted = (await rig.Service.BeginAsync("a", first.RequestId)).Value!;
        restarted.RequestId.Should().NotBe(first.RequestId);
        restarted.Status.Should().Be("pending");
        rig.Azoa.Created.Should().Be(2);
        rig.Azoa.SetStatus(restarted.RequestId, "declined");
        (await rig.Service.BeginAsync("a", restarted.RequestId)).Value!.RequestId.Should().NotBe(restarted.RequestId);
        rig.Azoa.Created.Should().Be(3);
    }

    [PostgresFact]
    public async Task IfAzoaEverReplaysKeys_ApprovedIsFinalAndStartsNothing()
    {
        var rig = Rig(replayKeys: true);
        var first = (await rig.Service.BeginAsync("a", null)).Value!;
        rig.Azoa.SetStatus(first.RequestId, "approved");
        var postsBefore = rig.Azoa.Posts;
        var withId = await rig.Service.BeginAsync("a", first.RequestId);
        withId.Value!.Status.Should().Be("approved");
        rig.Azoa.Posts.Should().Be(postsBefore);
        rig.Clock.Advance(TimeSpan.FromHours(5));
        var bare = await rig.Service.BeginAsync("a", null);
        bare.Value!.RequestId.Should().Be(first.RequestId);
        bare.Value.Status.Should().Be("approved");
        rig.Azoa.Created.Should().Be(1);
    }

    [PostgresFact]
    public async Task IfAzoaEverReplaysKeys_ForeignHandoffReachedMidWalkRefusesTheWholeOperation()
    {
        var rig = Rig(leaky: true, replayKeys: true);
        rig.Azoa.ForeignDeclinedSecond = true;
        await rig.Service.BeginAsync("a", null);
        rig.Clock.Advance(TimeSpan.FromHours(2));
        var result = await rig.Service.BeginAsync("a", null);
        result.IsSuccess.Should().BeFalse();
        result.Type.Should().Be(ResultType.NotFound);
        rig.Azoa.Created.Should().Be(2);
    }

    [PostgresFact]
    public async Task IfAzoaEverReplaysKeys_ClockSkewWithinLeewayResumesAndAzoaRefusingARestartResumesToo()
    {
        var rig = Rig(replayKeys: true);
        var first = (await rig.Service.BeginAsync("a", null)).Value!;
        rig.Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(60));
        (await rig.Service.BeginAsync("a", null)).Value!.RequestId.Should().Be(first.RequestId);
        rig.Azoa.Created.Should().Be(1);

        rig.Azoa.RefuseRestart = true;
        rig.Clock.Advance(TimeSpan.FromMinutes(5));
        var resumed = await rig.Service.BeginAsync("a", first.RequestId);
        resumed.IsSuccess.Should().BeTrue(resumed.Error);
        resumed.Value!.RequestId.Should().Be(first.RequestId);
        rig.Azoa.Created.Should().Be(1);
    }

    [PostgresFact]
    public async Task EmailDeliveryIsAcceptedAndSentToTheStoredAddress()
    {
        var rig = Rig(delivery: "email");
        var result = await rig.Service.BeginAsync("a", null);
        result.Value!.Delivery.Should().Be("email");
        rig.Azoa.DeliveryEmails.Should().OnlyContain(email => email == "a@example.test");
        rig.Azoa.DeliveryEmails.Should().NotBeEmpty();
    }

    [PostgresFact]
    public async Task UnverifiedEmailIsRefusedWithTheEmailStepAndAzoaIsNotCalled()
    {
        var rig = Rig();
        var result = await rig.Service.BeginAsync("unverified", null);
        result.Type.Should().Be(ResultType.Forbidden);
        result.Error.Should().Contain("email");
        rig.Azoa.Calls.Should().Be(0);
    }

    [PostgresFact]
    public async Task ANodeThatOnlyLogsTheDeliveryIsRefusedAsUnavailableAndNothingIsShown()
    {
        var rig = Rig(delivery: "operator_stub");

        var begin = await rig.Service.BeginAsync("a", null);

        begin.Type.Should().Be(ResultType.Conflict);
        begin.Value.Should().BeNull();
        // The row the node made is unreadable through us too: no entry can show a request nothing reaches the member for.
        var read = await rig.Service.ReadAsync("a", rig.Azoa.LastRequestId!);
        read.Type.Should().Be(ResultType.Conflict);
        read.Error.Should().Be("Account handoff is not available on this deployment.");
        read.Value.Should().BeNull();
    }

    [PostgresFact]
    public async Task AMemberRefusedDuringTheStubPeriodIsNotBlockedOnceTheNodeStartsEmailing()
    {
        var rig = Rig(delivery: "operator_stub", replayKeys: true);
        (await rig.Service.BeginAsync("a", null)).Type.Should().Be(ResultType.Conflict);
        // Pressed again in the same hour: the node replays its stub answers, still refused.
        (await rig.Service.BeginAsync("a", null)).Type.Should().Be(ResultType.Conflict);

        rig.Azoa.Delivery = "email";
        // The next hour bucket restarts the replayed stub under a fresh key (still inside the stub's own 1 h + leeway).
        rig.Clock.Advance(TimeSpan.FromMinutes(61));
        var begin = await rig.Service.BeginAsync("a", null);

        begin.IsSuccess.Should().BeTrue();
        begin.Value!.Delivery.Should().Be("email");
    }

    [PostgresFact]
    public async Task AQaSubjectPrefixLetsThatMemberUseTheLoggedDeliveryAndNobodyElse()
    {
        var rig = Rig(delivery: "operator_stub", stubPrefix: "qa-");

        (await rig.Service.BeginAsync("qa-amara", null)).IsSuccess.Should().BeTrue();
        (await rig.Service.BeginAsync("b", null)).Type.Should().Be(ResultType.Conflict);
    }

    private static User Member(string id, string? avatar) => new()
    {
        id = id, email = id + "@example.test", emailVerified = DateTime.UtcNow, azoaAvatarId = avatar,
        createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow,
    };

    private ArdaNovaDbContext NewContext() => new(_options!);

    private Rigging Rig(string? enabled = "true", string delivery = "email", bool leaky = false, bool replayKeys = false, string? stubPrefix = null)
    {
        var clock = new ManualClock();
        var azoa = new FakeAzoa(clock, delivery, leaky, new() { ["a"] = _avatarA, ["b"] = _avatarB, ["qa-amara"] = _avatarQa }) { ReplayKeys = replayKeys };
        var gateway = new AzoaCustodialAccountGateway(new AzoaCustodialNodeClient(
            new HttpClient(azoa) { BaseAddress = new Uri("https://node.example") }, NullLogger<AzoaCustodialNodeClient>.Instance),
            clock: clock);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Azoa:ClaimInvites:Enabled"] = enabled, ["Azoa:ClaimInvites:Delivery"] = "email", ["Azoa:ClaimInvites:OperatorStubSubjectPrefixes:0"] = stubPrefix, ["NEXTJS_URL"] = Origin }).Build();
        var service = new AzoaAccountHandoffService(new Repository<User>(NewContext()), gateway, config);
        return new(service, azoa, clock);
    }

    private sealed record Rigging(AzoaAccountHandoffService Service, FakeAzoa Azoa, ManualClock Clock);

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    /// <summary>AZOA handoff routes: replays a key's first answer, scopes reads to the subject, lets tests move state.</summary>
    private sealed class FakeAzoa(ManualClock clock, string delivery, bool leaky, Dictionary<string, string> avatars)
        : HttpMessageHandler
    {
        private sealed record Row(string Id, string Subject, string Status, DateTimeOffset ExpiresAt, string Delivery);
        private readonly Dictionary<string, Row> _rows = [];
        private readonly Dictionary<string, string> _replays = [];
        public int Created { get; private set; }
        public int Posts { get; private set; }
        public int Calls { get; private set; }
        public int ResendCalls { get; private set; }
        public List<string> CreateKeys { get; } = [];
        public List<string?> DeliveryEmails { get; } = [];
        public string Delivery { get; set; } = delivery;
        public string? LastRequestId { get; private set; }
        public bool RefuseRestart { get; set; }
        public bool ReplayKeys { get; set; }
        public bool ForeignDeclinedSecond { get; set; }

        public void SetStatus(string id, string status) => _rows[id] = _rows[id] with { Status = status };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            var parts = request.RequestUri!.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var subject = Uri.UnescapeDataString(parts[3]);
            if (request.Method == HttpMethod.Get)
            {
                var id = parts[5];
                return _rows.TryGetValue(id, out var row) && (leaky || row.Subject == subject)
                    ? Ok(Snapshot(row)) : new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            Posts++;
            var key = request.Headers.GetValues("Idempotency-Key").Single();
            using (var sent = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)))
                DeliveryEmails.Add(sent.RootElement.GetProperty("deliveryEmail").GetString());
            if (ReplayKeys && _replays.TryGetValue(key, out var replay)) return Ok(replay);
            string body;
            if (parts.Length == 7)
            {
                ResendCalls++;
                body = Snapshot(_rows[parts[5]]);
            }
            else
            {
                if (RefuseRestart && key.Contains(":after:")) return new HttpResponseMessage(HttpStatusCode.Conflict);
                CreateKeys.Add(key);
                Created++;
                var foreign = ForeignDeclinedSecond && Created == 2;
                var row = new Row(Guid.NewGuid().ToString(), foreign ? "b" : subject, foreign ? "declined" : "pending",
                    clock.GetUtcNow().AddHours(1), Delivery);
                _rows[row.Id] = row;
                LastRequestId = row.Id;
                body = Snapshot(row);
            }
            _replays[key] = body;
            return Ok(body);
        }

        private string Snapshot(Row row) => JsonSerializer.Serialize(new
        {
            requestId = row.Id, targetUserId = avatars[row.Subject], ownership = "custodial", status = row.Status,
            expiresAt = row.ExpiresAt, delivery = row.Delivery,
        });

        private static HttpResponseMessage Ok(string result) => new(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"isError\":false,\"result\":" + result + "}", Encoding.UTF8, "application/json"),
        };
    }
}
