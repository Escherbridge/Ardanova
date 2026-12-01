using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArdaNova.API.Controllers;
using ArdaNova.API.Filters;
using ArdaNova.API.Middleware;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Azoa;
using ArdaNova.Infrastructure.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Npgsql.NameTranslation;

namespace ArdaNova.API.Tests.Flows;

/// <summary>
/// Administrator re-arm of parked release-mandate windows, over real HTTP through the production auth pipeline, the real
/// service and store, and a throwaway Postgres database. Re-arm never calls AZOA, so there is no node to fake.
/// Without <c>ARDANOVA_TEST_POSTGRES</c> every test reports SKIPPED.
/// </summary>
[Trait("Category", "Database")]
public sealed class ReleaseMandateRearmFlowTests : IAsyncLifetime
{
    private const string ServiceKey = "rearm-service-key-0123456789012345678901234";
    private const string AdminKey = "rearm-admin-key-01234567890123456789012345";
    private const string ActorKey = "rearm-actor-key-01234567890123456789012345";
    private const string Admin = "admin-1";
    private const string RouteBase = "/api/admin/release-mandates";
    private static readonly DateTime Window = new(2027, 1, 23, 0, 0, 0, DateTimeKind.Utc);

    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _source;
    private WebApplication? _app;
    private HttpClient? _client;

    public async Task InitializeAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(PostgresTestServer.ConnectionString!)
            { Database = "ardanova_w3_rearm_" + Guid.NewGuid().ToString("N")[..8] };
        var enums = typeof(AllocationStatus).Assembly.GetTypes().Where(t => t.IsEnum && t.Namespace == "ArdaNova.Domain.Models.Enums").ToList();
        var translator = new NpgsqlNullNameTranslator();
        var source = new NpgsqlDataSourceBuilder(connection.ConnectionString);
        foreach (var type in enums) source.MapEnum(type, type.Name, translator);
        _source = source.Build();
        _options = new DbContextOptionsBuilder<ArdaNovaDbContext>().UseNpgsql(_source, pg =>
        {
            foreach (var type in enums) pg.MapEnum(type, type.Name, "public", translator);
        }).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)).Options;

        await using (var db = NewContext())
        {
            await db.Database.EnsureCreatedAsync();
            var now = DateTime.UtcNow;
            foreach (var id in new[] { "owner", Admin, "worker" })
                db.Users.Add(new User { id = id, email = id + "@example.test", createdAt = now, updatedAt = now });
            db.Projects.Add(new Project { id = "project", slug = "rearm-project", title = "Rearm project", createdById = "owner", createdAt = now, updatedAt = now });
            db.ProjectTokenConfigs.Add(new ProjectTokenConfig { id = "config", projectId = "project", unitName = "Units",
                gateStatus = ProjectGateStatus.ACTIVE, createdAt = now, updatedAt = now });
            await db.SaveChangesAsync();
        }
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
        if (_options is not null)
            await using (var db = NewContext()) await db.Database.EnsureDeletedAsync();
        if (_source is not null) await _source.DisposeAsync();
    }

    [PostgresFact]
    public async Task AdministratorRearmsAParkedWindow_ActorFromTheSignatureNotTheBody_ReasonStored_StateReported()
    {
        await StartAsync(switchOn: true);
        await SeedParkedAsync("alloc-1", attemptCount: 20, code: "ATTEMPTS_EXHAUSTED");

        var response = await PostAsync("alloc-1", Admin, AdminRole, adminKey: true,
            new { holdId = "alloc-1-window", mandateIds = new[] { "mandate-a" }, reason = "  Checked the node: nothing live  ", acknowledgedByUserId = "owner" });

        response.Status.Should().Be(HttpStatusCode.OK);
        response.Json.GetProperty("state").GetString().Should().Be(AzoaHoldStates.Held);
        response.Json.GetProperty("attemptState").GetString().Should().Be("REFUSED");
        response.Json.GetProperty("actedBy").GetString().Should().Be(Admin);
        await using var db = NewContext();
        var acknowledgement = await db.ReleaseMandateAcknowledgements.AsNoTracking().SingleAsync();
        (acknowledgement.mandateId, acknowledgement.tokenAllocationId, acknowledgement.acknowledgedByUserId, acknowledgement.note)
            .Should().Be(("mandate-a", "alloc-1", Admin, "Checked the node: nothing live"));
        var attempt = await db.ReleaseMandateAttempts.AsNoTracking().SingleAsync();
        (attempt.state, attempt.attemptCount, attempt.failureCode).Should().Be((ReleaseMandateAttemptState.REFUSED, 0, "REARMED"));
        (await db.TokenAllocations.AsNoTracking().SingleAsync()).workerHoldState.Should().Be(AzoaHoldStates.Held);
    }

    [PostgresTheory]
    [InlineData(false, false, null, HttpStatusCode.Unauthorized)]
    [InlineData(true, true, "INDIVIDUAL", HttpStatusCode.Forbidden)]
    [InlineData(false, true, AdminRole, HttpStatusCode.Forbidden)]
    [InlineData(true, false, AdminRole, HttpStatusCode.Unauthorized)]
    public async Task CallersWhoAreNotVerifiedAdministratorsWithTheAdminKey_AreRefused_AndNothingChanges(
        bool adminKey, bool withActor, string? role, HttpStatusCode expected)
    {
        await StartAsync(switchOn: true);
        await SeedParkedAsync("alloc-1", attemptCount: 20, code: "ATTEMPTS_EXHAUSTED");

        var rearm = await PostAsync("alloc-1", withActor ? Admin : null, role, adminKey,
            new { holdId = "alloc-1-window", mandateIds = new[] { "mandate-a" }, reason = "why" });
        var review = await GetAsync("/review", withActor ? Admin : null, role, adminKey);

        rearm.Status.Should().Be(expected);
        review.Status.Should().Be(expected);
        await AssertParkedUntouchedAsync();
    }

    [PostgresFact]
    public async Task SwitchOff_RefusesEveryRearm_AndChangesNothing_ButTheReviewStillReadsAndSaysSo()
    {
        await StartAsync(switchOn: false);
        await SeedParkedAsync("alloc-1", attemptCount: 20, code: "ATTEMPTS_EXHAUSTED");

        var rearm = await PostAsync("alloc-1", Admin, AdminRole, adminKey: true,
            new { holdId = "alloc-1-window", mandateIds = new[] { "mandate-a" }, reason = "why" });
        var review = await GetAsync("/review", Admin, AdminRole, adminKey: true);

        rearm.Status.Should().Be(HttpStatusCode.Forbidden);
        rearm.Json.GetProperty("error").GetString().Should().Be(ReleaseMandateRearm.SwitchedOff);
        review.Status.Should().Be(HttpStatusCode.OK);
        review.Json.GetProperty("switchEnabled").GetBoolean().Should().BeFalse();
        review.Json.GetProperty("rows").GetArrayLength().Should().Be(1);
        await AssertParkedUntouchedAsync(expectedRefusedEvents: 1);
    }

    [PostgresFact]
    public async Task ARearmThatNamesTheWrongWindowOrAForeignMandateOrARowNotInReview_IsRefused_AndChangesNothing()
    {
        await StartAsync(switchOn: true);
        await SeedParkedAsync("alloc-1", attemptCount: 20, code: "ATTEMPTS_EXHAUSTED");
        await SeedParkedAsync("alloc-2", attemptCount: 1, code: "HOLD_NOT_RELEASABLE");
        await SeedAcknowledgementAsync("alloc-2", "belongs-to-two");
        await SeedHealthyAsync("alloc-3");

        var stale = await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "an-older-window", mandateIds = new[] { "m" }, reason = "why" });
        var foreign = await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "alloc-1-window", mandateIds = new[] { "belongs-to-two" }, reason = "why" });
        var notParked = await PostAsync("alloc-3", Admin, AdminRole, true, new { holdId = "alloc-3-window", mandateIds = new[] { "m" }, reason = "why" });
        var noReason = await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "alloc-1-window", mandateIds = new[] { "m" }, reason = " " });
        var noIds = await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "alloc-1-window", mandateIds = Array.Empty<string>(), reason = "why" });

        (stale.Status, foreign.Status, notParked.Status).Should().Be((HttpStatusCode.Conflict, HttpStatusCode.Conflict, HttpStatusCode.Conflict));
        stale.Json.GetProperty("error").GetString().Should().Be(ReleaseMandateRearm.WindowMismatch);
        foreign.Json.GetProperty("error").GetString().Should().Be(ReleaseMandateRearm.AcknowledgedElsewhere);
        notParked.Json.GetProperty("error").GetString().Should().Be(ReleaseMandateRearm.NotInReview);
        (noReason.Status, noIds.Status).Should().Be((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest));
        await using var db = NewContext();
        (await db.ReleaseMandateAcknowledgements.AsNoTracking().CountAsync()).Should().Be(1, "only the seeded foreign acknowledgement exists");
        (await db.TokenAllocations.AsNoTracking().SingleAsync(row => row.id == "alloc-1")).workerHoldState.Should().Be(ReleaseMandateStates.NeedsReview);
        (await db.ReleaseMandateAttempts.AsNoTracking().SingleAsync(row => row.tokenAllocationId == "alloc-1")).attemptCount.Should().Be(20);
    }

    [PostgresFact]
    public async Task ReviewListsParkedAndCappedWindowsWithCodeAndMessage_NotHealthyOnesOrOldWindows()
    {
        await StartAsync(switchOn: true);
        await SeedParkedAsync("alloc-1", attemptCount: 20, code: "HOLD_NOT_RELEASABLE", message: "AZOA says the hold cannot be released; contact the operator.");
        await SeedHealthyAsync("alloc-3");
        await SeedCappedReadingAsync("alloc-4", attemptCount: 21);
        await SeedHealthyAsync("alloc-5", attemptCount: 3);
        await SeedStaleReviewAttemptAsync("alloc-3");

        var review = await GetAsync("/review", Admin, AdminRole, adminKey: true);

        review.Status.Should().Be(HttpStatusCode.OK);
        review.Json.GetProperty("switchEnabled").GetBoolean().Should().BeTrue();
        var rows = review.Json.GetProperty("rows").EnumerateArray().ToList();
        rows.Select(row => row.GetProperty("allocationId").GetString()).Should().BeEquivalentTo("alloc-1", "alloc-4");
        var parked = rows.Single(row => row.GetProperty("allocationId").GetString() == "alloc-1");
        parked.GetProperty("code").GetString().Should().Be("HOLD_NOT_RELEASABLE");
        parked.GetProperty("message").GetString().Should().Contain("contact the operator");
        parked.GetProperty("readOnlyReconcile").GetBoolean().Should().BeFalse();
        rows.Single(row => row.GetProperty("allocationId").GetString() == "alloc-4").GetProperty("readOnlyReconcile").GetBoolean().Should().BeTrue();
    }

    // -- audit events and the per-window cap ---------------------------------------------------------

    [PostgresFact]
    public async Task AnAcceptedRearm_WritesOneRearmedEvent_WithActorReasonIdsAndWindow_AndTheStateChanges()
    {
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        await StartAsync(switchOn: true, clock);
        await SeedParkedAsync("alloc-1", attemptCount: 20, code: "ATTEMPTS_EXHAUSTED");

        var response = await PostAsync("alloc-1", Admin, AdminRole, true,
            new { holdId = "alloc-1-window", mandateIds = new[] { "mandate-a", "mandate-b" }, reason = "  Checked the node  " });

        response.Status.Should().Be(HttpStatusCode.OK);
        var rearm = (await EventsAsync()).Should().ContainSingle().Subject;
        (rearm.outcome, rearm.refusalCode, rearm.actorUserId, rearm.reason, rearm.tokenAllocationId, rearm.holdId)
            .Should().Be(("REARMED", null, Admin, "Checked the node", "alloc-1", "alloc-1-window"));
        JsonSerializer.Deserialize<string[]>(rearm.mandateIdsJson).Should().Equal("mandate-a", "mandate-b");
        rearm.createdAt.Should().BeCloseTo(clock.GetUtcNow().UtcDateTime, TimeSpan.FromSeconds(1));
        await using var db = NewContext();
        (await db.TokenAllocations.AsNoTracking().SingleAsync()).workerHoldState.Should().Be(AzoaHoldStates.Held);
    }

    [PostgresFact]
    public async Task ARepeatRearmNamingAnAlreadyAcknowledgedId_AddsNoAcknowledgement_ButStillAddsAnEvent()
    {
        await StartAsync(switchOn: true);
        await SeedParkedAsync("alloc-1", attemptCount: 20, code: "ATTEMPTS_EXHAUSTED");
        var body = new { holdId = "alloc-1-window", mandateIds = new[] { "mandate-a" }, reason = "again" };

        (await PostAsync("alloc-1", Admin, AdminRole, true, body)).Status.Should().Be(HttpStatusCode.OK);
        await ReparkAsync("alloc-1");
        (await PostAsync("alloc-1", Admin, AdminRole, true, body)).Status.Should().Be(HttpStatusCode.OK);

        await using var db = NewContext();
        (await db.ReleaseMandateAcknowledgements.AsNoTracking().CountAsync()).Should().Be(1);
        (await EventsAsync()).Select(e => e.outcome).Should().Equal("REARMED", "REARMED");
    }

    [PostgresFact]
    public async Task EveryRefusalThatReachesTheService_WritesOneRefusedEventWithItsCode_AndChangesNothingElse()
    {
        await StartAsync(switchOn: true);
        await SeedParkedAsync("alloc-1", attemptCount: 20, code: "ATTEMPTS_EXHAUSTED");
        await SeedParkedAsync("alloc-2", attemptCount: 1, code: "HOLD_NOT_RELEASABLE");
        await SeedAcknowledgementAsync("alloc-2", "belongs-to-two");
        await SeedHealthyAsync("alloc-3");

        await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "an-older-window", mandateIds = new[] { "m" }, reason = "why" });
        await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "alloc-1-window", mandateIds = new[] { "belongs-to-two" }, reason = "why" });
        await PostAsync("alloc-3", Admin, AdminRole, true, new { holdId = "alloc-3-window", mandateIds = new[] { "m" }, reason = "why" });
        await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "alloc-1-window", mandateIds = Array.Empty<string>(), reason = "why" });
        await PostAsync("alloc-1", "not-a-user", AdminRole, true, new { holdId = "alloc-1-window", mandateIds = new[] { "m" }, reason = "why" });

        var events = await EventsAsync();
        events.Select(e => (e.outcome, e.refusalCode)).Should().Equal(
            ("REFUSED", "WINDOW_MISMATCH"), ("REFUSED", "ACKNOWLEDGED_ELSEWHERE"), ("REFUSED", "NOT_IN_REVIEW"),
            ("REFUSED", "MANDATE_IDS_REQUIRED"), ("REFUSED", "ACKNOWLEDGER_REQUIRED"));
        events[1].actorUserId.Should().Be(Admin);
        events[4].actorUserId.Should().BeNull("an unknown user cannot be a foreign key");
        events[4].reason.Should().Be("[actor:not-a-user] why", "the asserted id is not lost with the foreign key");
        events[1].reason.Should().Be("why", "a known actor needs no prefix");
        events.Select(e => e.mandateIdsJson).Should().OnlyContain(json => json.StartsWith("["), "every writer sets the ids explicitly, never the empty string");
        JsonSerializer.Deserialize<string[]>(events[1].mandateIdsJson).Should().Equal("belongs-to-two");
        await using var db = NewContext();
        (await db.TokenAllocations.AsNoTracking().SingleAsync(row => row.id == "alloc-1")).workerHoldState.Should().Be(ReleaseMandateStates.NeedsReview);
        (await db.ReleaseMandateAcknowledgements.AsNoTracking().CountAsync()).Should().Be(1, "only the seeded foreign acknowledgement");
    }

    [PostgresFact]
    public async Task ARefusalDecidedBeforeTheStore_ByAnUnknownActor_StillCarriesTheAssertedActorId()
    {
        await StartAsync(switchOn: false);
        await SeedParkedAsync("alloc-1", attemptCount: 20, code: "ATTEMPTS_EXHAUSTED");

        await PostAsync("alloc-1", "ghost-admin", AdminRole, true, new { holdId = "alloc-1-window", mandateIds = new[] { "m" }, reason = "why" });
        await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "alloc-1-window", mandateIds = new[] { "m" }, reason = "known" });

        var events = await EventsAsync();
        (events[0].actorUserId, events[0].reason).Should().Be(((string?)null, "[actor:ghost-admin] why"));
        (events[1].actorUserId, events[1].reason).Should().Be((Admin, "known"));
    }

    [PostgresFact]
    public async Task TheReviewReadReturnsAtMostTwoHundredRows()
    {
        await StartAsync(switchOn: true);
        await using (var db = NewContext())
        {
            for (var index = 0; index < 201; index++)
            {
                var id = "bulk-" + index;
                db.TokenAllocations.Add(Allocation(id, ReleaseMandateStates.NeedsReview));
                db.ReleaseMandateAttempts.Add(Attempt(id, id + "-window", ReleaseMandateAttemptState.NEEDS_REVIEW, 20, "ATTEMPTS_EXHAUSTED", "parked"));
            }

            await db.SaveChangesAsync();
        }

        var review = await GetAsync("/review", Admin, AdminRole, adminKey: true);

        review.Json.GetProperty("rows").GetArrayLength().Should().Be(200);
        review.Json.GetProperty("truncated").GetBoolean().Should().BeTrue();
    }

    [PostgresFact]
    public async Task ATypedLeadingActorMarker_IsEscaped_SoOnlyTheServerCanWriteOne()
    {
        await StartAsync(switchOn: true);
        await SeedParkedAsync("alloc-1", attemptCount: 20, code: "ATTEMPTS_EXHAUSTED");

        await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "an-older-window", mandateIds = new[] { "m" }, reason = "[actor:other-admin] approved" });
        await PostAsync("alloc-1", "ghost-admin", AdminRole, true, new { holdId = "alloc-1-window", mandateIds = new[] { "m" }, reason = "[actor:other-admin] approved" });
        await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "alloc-1-window", mandateIds = new[] { "mandate-a" }, reason = "[actor:other-admin] accepted" });

        var events = await EventsAsync();
        events[0].reason.Should().StartWith("\\[actor:other-admin]", "a known user's typed marker is escaped, not left looking like the server's");
        events[1].reason.Should().Be("[actor:ghost-admin] \\[actor:other-admin] approved", "the real asserted id stays the only unescaped marker");
        events[2].reason.Should().StartWith("\\[actor:");
        await using var db = NewContext();
        (await db.ReleaseMandateAcknowledgements.AsNoTracking().SingleAsync()).note.Should().StartWith("\\[actor:");
    }

    [PostgresFact]
    public async Task TheFourthAcceptedRearmInADay_IsRefusedWithTheCapCode_RecordedAsRefused_ThenAcceptedAgainOnceTheWindowRolls()
    {
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        await StartAsync(switchOn: true, clock);
        await SeedParkedAsync("alloc-1", attemptCount: 20, code: "ATTEMPTS_EXHAUSTED");
        var body = new { holdId = "alloc-1-window", mandateIds = new[] { "mandate-a" }, reason = "again" };

        for (var count = 0; count < 3; count++)
        {
            (await PostAsync("alloc-1", Admin, AdminRole, true, body)).Status.Should().Be(HttpStatusCode.OK);
            await ReparkAsync("alloc-1");
            clock.Advance(TimeSpan.FromHours(1));
        }
        var fourth = await PostAsync("alloc-1", Admin, AdminRole, true, body);

        fourth.Status.Should().Be(HttpStatusCode.Conflict);
        fourth.Json.GetProperty("error").GetString().Should().Be(ReleaseMandateRearm.RearmLimitReached);
        var events = await EventsAsync();
        events.Select(e => e.outcome).Should().Equal("REARMED", "REARMED", "REARMED", "REFUSED");
        events[3].refusalCode.Should().Be("REARM_LIMIT_REACHED");
        await using (var db = NewContext())
        {
            (await db.TokenAllocations.AsNoTracking().SingleAsync()).workerHoldState.Should().Be(ReleaseMandateStates.NeedsReview);
            (await db.ReleaseMandateAttempts.AsNoTracking().SingleAsync()).attemptCount.Should().Be(20);
        }

        clock.Advance(TimeSpan.FromHours(22));   // the first accepted re-arm is now 25 h old
        (await PostAsync("alloc-1", Admin, AdminRole, true, body)).Status.Should().Be(HttpStatusCode.OK);
    }

    [PostgresFact]
    public async Task TwoConcurrentRearmsWithOneSlotLeft_AcceptExactlyOne()
    {
        await StartAsync(switchOn: true);
        await SeedParkedAsync("alloc-1", attemptCount: 20, code: "ATTEMPTS_EXHAUSTED");
        await SeedAcceptedEventsAsync("alloc-1", 2, DateTime.UtcNow.AddHours(-1));
        var body = new { holdId = "alloc-1-window", mandateIds = new[] { "mandate-a" }, reason = "race" };

        var replies = await Task.WhenAll(PostAsync("alloc-1", Admin, AdminRole, true, body), PostAsync("alloc-1", Admin, AdminRole, true, body));

        replies.Select(reply => reply.Status).Should().BeEquivalentTo(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });
        var events = await EventsAsync();
        events.Count(e => e.outcome == "REARMED").Should().Be(3);
        events.Count(e => e.outcome == "REFUSED").Should().Be(1);
    }

    [PostgresFact]
    public async Task WhenTheEventCannotBeWritten_TheRearmDoesNotHappen()
    {
        await StartAsync(switchOn: true);
        await SeedParkedAsync("alloc-1", attemptCount: 20, code: "ATTEMPTS_EXHAUSTED");
        await using (var db = NewContext())
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE FUNCTION refuse_rearm_event() RETURNS trigger AS $$ BEGIN RAISE EXCEPTION 'event write refused'; END $$ LANGUAGE plpgsql;
                CREATE TRIGGER refuse_rearm_event BEFORE INSERT ON "ReleaseMandateRearmEvent" FOR EACH ROW EXECUTE FUNCTION refuse_rearm_event();
                """);
        }

        var response = await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "alloc-1-window", mandateIds = new[] { "mandate-a" }, reason = "why" });

        response.Status.Should().Be(HttpStatusCode.InternalServerError);
        await AssertParkedUntouchedAsync();
    }

    [PostgresFact]
    public async Task OversizedDuplicateOrBlankInput_Is400AndRecordsNothing_WhileInputAtTheLimitsIsAccepted()
    {
        await StartAsync(switchOn: true);
        await SeedParkedAsync("alloc-1", attemptCount: 20, code: "ATTEMPTS_EXHAUSTED");
        string Id(int number) => number.ToString().PadLeft(200, 'x');
        var tooMany = Enumerable.Range(0, 11).Select(Id).ToArray();
        var atLimit = Enumerable.Range(0, 10).Select(Id).ToArray();

        var replies = new[]
        {
            await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "alloc-1-window", mandateIds = tooMany, reason = "why" }),
            await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "alloc-1-window", mandateIds = new[] { new string('y', 201) }, reason = "why" }),
            await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "alloc-1-window", mandateIds = new[] { "a", " a " }, reason = "why" }),
            await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "alloc-1-window", mandateIds = new[] { "a", " " }, reason = "why" }),
            await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "alloc-1-window", mandateIds = new[] { "a" }, reason = new string('r', 501) }),
        };

        replies.Select(reply => reply.Status).Should().OnlyContain(status => status == HttpStatusCode.BadRequest);
        await AssertParkedUntouchedAsync();
        (await PostAsync("alloc-1", Admin, AdminRole, true,
            new { holdId = "alloc-1-window", mandateIds = atLimit, reason = new string('r', 500) })).Status.Should().Be(HttpStatusCode.OK);
    }

    [PostgresFact]
    public async Task TheReviewRead_ShowsAcceptedRearmsInTheLastDay_AndTheLastOnesActorTimeAndReason()
    {
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        await StartAsync(switchOn: true, clock);
        await SeedParkedAsync("alloc-1", attemptCount: 20, code: "ATTEMPTS_EXHAUSTED");
        await SeedParkedAsync("alloc-2", attemptCount: 1, code: "HOLD_NOT_RELEASABLE");
        await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "alloc-1-window", mandateIds = new[] { "a" }, reason = "first" });
        await ReparkAsync("alloc-1");
        clock.Advance(TimeSpan.FromHours(2));
        await PostAsync("alloc-1", Admin, AdminRole, true, new { holdId = "alloc-1-window", mandateIds = new[] { "a" }, reason = "second" });
        await ReparkAsync("alloc-1");
        await PostAsync("alloc-2", Admin, AdminRole, true, new { holdId = "an-older-window", mandateIds = new[] { "b" }, reason = "refused is not counted" });

        var review = await GetAsync("/review", Admin, AdminRole, true);

        var rows = review.Json.GetProperty("rows").EnumerateArray().ToDictionary(row => row.GetProperty("allocationId").GetString()!);
        rows["alloc-1"].GetProperty("rearmsLast24Hours").GetInt32().Should().Be(2);
        var last = rows["alloc-1"].GetProperty("lastRearm");
        (last.GetProperty("actorUserId").GetString(), last.GetProperty("reason").GetString()).Should().Be((Admin, "second"));
        last.GetProperty("at").GetDateTimeOffset().Should().BeCloseTo(clock.GetUtcNow(), TimeSpan.FromSeconds(1));
        rows["alloc-2"].GetProperty("rearmsLast24Hours").GetInt32().Should().Be(0);
        rows["alloc-2"].GetProperty("lastRearm").ValueKind.Should().Be(JsonValueKind.Null);
        clock.Advance(TimeSpan.FromHours(23));
        var later = await GetAsync("/review", Admin, AdminRole, true);
        later.Json.GetProperty("rows").EnumerateArray().Single(row => row.GetProperty("allocationId").GetString() == "alloc-1")
            .GetProperty("rearmsLast24Hours").GetInt32().Should().Be(1, "only the second is inside the last 24 hours");
    }

    private async Task<List<ReleaseMandateRearmEvent>> EventsAsync()
    {
        await using var db = NewContext();
        return await db.ReleaseMandateRearmEvents.AsNoTracking().OrderBy(e => e.createdAt).ThenBy(e => e.id).ToListAsync();
    }

    private async Task ReparkAsync(string id)
    {
        await using var db = NewContext();
        await db.TokenAllocations.Where(row => row.id == id).ExecuteUpdateAsync(set => set.SetProperty(row => row.workerHoldState, ReleaseMandateStates.NeedsReview));
        await db.ReleaseMandateAttempts.Where(row => row.tokenAllocationId == id)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.state, ReleaseMandateAttemptState.NEEDS_REVIEW).SetProperty(row => row.attemptCount, 20));
    }

    private async Task SeedAcceptedEventsAsync(string allocationId, int count, DateTime at)
    {
        await using var db = NewContext();
        for (var index = 0; index < count; index++)
            db.ReleaseMandateRearmEvents.Add(new ReleaseMandateRearmEvent
            {
                id = $"seeded-{allocationId}-{index}", tokenAllocationId = allocationId, holdId = allocationId + "-window", actorUserId = Admin,
                reason = "seeded", mandateIdsJson = "[]", outcome = "REARMED", createdAt = at.AddMinutes(index),
            });
        await db.SaveChangesAsync();
    }

    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private const string AdminRole = "ADMIN";

    private async Task AssertParkedUntouchedAsync(int expectedRefusedEvents = 0)
    {
        await using var db = NewContext();
        (await db.ReleaseMandateRearmEvents.AsNoTracking().CountAsync()).Should().Be(expectedRefusedEvents);
        (await db.ReleaseMandateRearmEvents.AsNoTracking().CountAsync(e => e.outcome == "REARMED")).Should().Be(0);
        (await db.ReleaseMandateAcknowledgements.AsNoTracking().CountAsync()).Should().Be(0);
        (await db.TokenAllocations.AsNoTracking().SingleAsync()).workerHoldState.Should().Be(ReleaseMandateStates.NeedsReview);
        var attempt = await db.ReleaseMandateAttempts.AsNoTracking().SingleAsync();
        (attempt.state, attempt.attemptCount).Should().Be((ReleaseMandateAttemptState.NEEDS_REVIEW, 20));
    }

    // -- seeding -----------------------------------------------------------------------------------

    private static TokenAllocation Allocation(string id, string? mirror) => new()
    {
        id = id, projectTokenConfigId = "config", recipientUserId = "worker", tokenAmount = 10,
        status = AllocationStatus.DISTRIBUTED, holderClass = TokenHolderClass.CONTRIBUTOR, holdChain = "Algorand",
        holdId = "award-" + id, holdState = AzoaHoldStates.ReleasedIntoHold, workerHoldId = id + "-window",
        workerHoldState = mirror, workerHoldReleasesAt = Window, createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow,
    };

    private static ReleaseMandateAttempt Attempt(string allocationId, string holdId, ReleaseMandateAttemptState state, int count, string? code, string? message) => new()
    {
        id = "attempt-" + allocationId + "-" + holdId, tokenAllocationId = allocationId, holdId = holdId, windowKey = "Algorand|" + holdId + "|key",
        requestKey = Guid.NewGuid().ToString("N"), state = state, attemptCount = count, failureCode = code, lastFailureMessage = message,
        requestPayloadHash = "hash", expiresAt = DateTime.UtcNow.AddDays(20), createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow,
    };

    private async Task SeedAsync(TokenAllocation allocation, ReleaseMandateAttempt attempt)
    {
        await using var db = NewContext();
        db.TokenAllocations.Add(allocation);
        db.ReleaseMandateAttempts.Add(attempt);
        await db.SaveChangesAsync();
    }

    private Task SeedParkedAsync(string id, int attemptCount, string code, string? message = null)
        => SeedAsync(Allocation(id, ReleaseMandateStates.NeedsReview),
            Attempt(id, id + "-window", ReleaseMandateAttemptState.NEEDS_REVIEW, attemptCount, code, message ?? "Gave up; contact the operator."));

    private Task SeedHealthyAsync(string id, int attemptCount = 1)
        => SeedAsync(Allocation(id, ReleaseMandateStates.Pending), Attempt(id, id + "-window", ReleaseMandateAttemptState.PENDING, attemptCount, null, null));

    private Task SeedCappedReadingAsync(string id, int attemptCount)
        => SeedAsync(Allocation(id, ReleaseMandateStates.Pending),
            Attempt(id, id + "-window", ReleaseMandateAttemptState.UNKNOWN, attemptCount, "ATTEMPTS_EXHAUSTED", "Stopped sending; reading the node."));

    private async Task SeedStaleReviewAttemptAsync(string allocationId)
    {
        await using var db = NewContext();
        db.ReleaseMandateAttempts.Add(Attempt(allocationId, "an-older-window", ReleaseMandateAttemptState.NEEDS_REVIEW, 9, "OLD", "an older window"));
        await db.SaveChangesAsync();
    }

    private async Task SeedAcknowledgementAsync(string allocationId, string mandateId)
    {
        await using var db = NewContext();
        db.ReleaseMandateAcknowledgements.Add(new ReleaseMandateAcknowledgement
        {
            id = "ack-" + mandateId, tokenAllocationId = allocationId, mandateId = mandateId, acknowledgedByUserId = "owner", acknowledgedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    // -- host and requests -------------------------------------------------------------------------

    private async Task StartAsync(bool switchOn, TimeProvider? clock = null, ReleaseMandateLimits? limits = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ApiKey:Key"] = ServiceKey, ["AdminApiKey:Key"] = AdminKey, ["ActorAssertion:HmacKey"] = ActorKey,
        });
        builder.Services.AddSingleton<ConcurrentDictionary<string, byte>>();
        builder.Services.AddScoped<IActorAssertionReplayLedger, InMemoryReplayLedger>();
        builder.Services.AddScoped(_ => NewContext());
        builder.Services.AddScoped<IReleaseMandateStore>(provider
            => new EfReleaseMandateStore(provider.GetRequiredService<ArdaNovaDbContext>(), Options.Create(new AzoaSettings())));
        builder.Services.AddScoped<IReleaseMandateService>(provider => new ReleaseMandateService(new ReleaseMandateSwitch(switchOn),
            provider.GetRequiredService<IReleaseMandateStore>(), [], NullLogger<ReleaseMandateService>.Instance, clock ?? TimeProvider.System, 50, 200,
            limits ?? ReleaseMandateLimits.Default));
        builder.Services.AddControllers(options => options.AddArdaNovaEndpointPolicies())
            .ConfigureApplicationPartManager(manager =>
            {
                manager.ApplicationParts.Add(new AssemblyPart(typeof(AdminReleaseMandatesController).Assembly));
                manager.FeatureProviders.Add(new OnlyController());
            })
            .AddArdaNovaErrorEnvelope();
        builder.Services.AddArdaNovaAuthentication();
        builder.Services.AddArdaNovaAuthorization();
        _app = builder.Build();
        _app.UseExceptionHandling();
        _app.UseApiKeyAuthentication();
        _app.UseActorAssertions();
        _app.UseAuthorization();
        _app.MapControllers();
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    private Task<Reply> GetAsync(string suffix, string? actor, string? role, bool adminKey)
        => SendAsync(HttpMethod.Get, RouteBase + suffix, actor, role, adminKey, body: null);

    private Task<Reply> PostAsync(string allocationId, string? actor, string? role, bool adminKey, object body)
        => SendAsync(HttpMethod.Post, $"{RouteBase}/{allocationId}/rearm", actor, role, adminKey, JsonSerializer.Serialize(body));

    private async Task<Reply> SendAsync(HttpMethod method, string target, string? actor, string? role, bool adminKey, string? body)
    {
        var request = new HttpRequestMessage(method, target);
        var bytes = body is null ? [] : Encoding.UTF8.GetBytes(body);
        var contentType = "";
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            contentType = "application/json;charset=utf-8";
        }
        request.Headers.Add("X-Api-Key", ServiceKey);
        if (adminKey) request.Headers.Add("X-Admin-Api-Key", AdminKey);
        if (actor is not null)
            request.Headers.Add(ActorAssertionMiddleware.HeaderName, Sign(actor, role ?? "INDIVIDUAL", method.Method, target, contentType, bytes));
        var response = await _client!.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return new Reply(response.StatusCode, string.IsNullOrWhiteSpace(text) ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    private static string Sign(string subject, string role, string method, string target, string contentType, byte[] body)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 2, issuer = "ardanova-next-bff", audience = "ardanova-api", subject, role, method, requestTarget = target, contentType,
            bodySha256 = Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant(), idempotencyKey = (string?)null,
            jti = Guid.NewGuid().ToString("D"), issuedAt = now, expiresAt = now + 60,
        });
        var encoded = Base64Url(payload);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(ActorKey));
        return $"{encoded}.{Base64Url(hmac.ComputeHash(Encoding.ASCII.GetBytes(encoded)))}";
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private ArdaNovaDbContext NewContext() => new(_options!);

    private sealed record Reply(HttpStatusCode Status, JsonElement Json);

    private sealed class OnlyController : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            feature.Controllers.Clear();
            feature.Controllers.Add(typeof(AdminReleaseMandatesController).GetTypeInfo());
        }
    }

    private sealed class InMemoryReplayLedger(ConcurrentDictionary<string, byte> consumed) : IActorAssertionReplayLedger
    {
        public Task<ActorAssertionReplayClaim> TryConsumeAsync(ActorAssertionReplayEntry entry, CancellationToken ct = default)
            => Task.FromResult(consumed.TryAdd(entry.Jti, 0) ? ActorAssertionReplayClaim.Consumed : ActorAssertionReplayClaim.Replay);
    }
}
