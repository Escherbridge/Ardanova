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
using ArdaNova.Infrastructure.Repositories;
using ArdaNova.Infrastructure.UnitOfWork;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ArdaNova.API.Tests.Flows;

/// <summary>
/// Round-3 hardening of the durable cash-out record: a conflict-safe reopen (proved against the partial unique index, created here under its real name),
/// the send-count bound, and the operator's resolve route over real HTTP through the production auth pipeline.
/// See Implementations/AGENTS.md §Cash-out intent.
/// </summary>
public sealed partial class CashOutIntentFlowTests
{
    private const string ServiceKey = "cashout-service-key-0123456789012345678901";
    private const string AdminKey = "cashout-admin-key-01234567890123456789012345";
    private const string ActorKey = "cashout-actor-key-01234567890123456789012345";
    private const string Admin = "admin-1";
    private const string AdminRole = "ADMIN";
    private const string ReviewRoute = "/api/admin/cash-out-intents/review";

    private WebApplication? _adminApp;
    private HttpClient? _adminClient;
    private readonly LogCapture _logs = new();

    // -- conflict-safe reopen ------------------------------------------------------------------------

    [PostgresFact]
    public async Task ARefusedIntentTheNodeLaterProvesLive_BesideANewOpenIntent_IsKeptForReviewNotDropped_AndTheOpenIntentIndexIsNeverViolated()
    {
        await CreateOpenIntentIndexAsync();
        _node.Script.Enqueue(Behaviour.Forbidden403Gate);
        _node.Script.Enqueue(Behaviour.Unavailable503);
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);
        Intents("user-1").Single().state.Should().Be(CashOutIntentState.FAILED);
        var second = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k2", AmountMinorUnits = 700 }, default));
        second.Status.Should().Be(503, "the node did not answer k2: it is open and unresolved");
        // The node did take k1 after all (e.g. a gate that was wrong at the time of the send).
        lock (_node.Rows) _node.Rows.Add(new FakeNode.Row { Avatar = AvatarOf("user-1").ToString(), Key = "k1", Amount = 500, Status = "Requested" });

        var revealed = Read(await Controller("user-1", On).VoidWithdrawal("k1", default));

        revealed.Status.Should().Be(200, "the reopen must not raise 23505 against the open-intent index");
        revealed.Body.GetProperty("outcome").GetString().Should().Be("revealed");
        var rows = Intents("user-1");
        var held = rows.Single(row => row.requestKey == "k1");
        (held.state, held.failureCode, held.nodeStatus).Should().Be((CashOutIntentState.FAILED, CashOutIntentCodes.NeedsReview, "Requested"));
        held.nodeIntentId.Should().Be(_node.Rows.Single(row => row.Key == "k1").Id, "the node's truth is recorded, not dropped");
        rows.Single(row => row.requestKey == "k2").state.Should().Be(CashOutIntentState.PENDING);

        var history = Read(await Controller("user-1", On).GetWithdrawals(default));
        history.Body.GetArrayLength().Should().Be(2, "the member sees both cash-outs");
        var shownHeld = history.Body.EnumerateArray().Single(item => item.GetProperty("amountMinorUnits").GetInt64() == 500);
        shownHeld.GetProperty("status").GetString().Should().Be("NeedsReview");
        shownHeld.GetProperty("statusMessage").GetString().Should().Be(CashOutIntentStore.ConflictReviewMessage);
        var review = await ReviewRows();
        review.EnumerateArray().Select(row => row.GetProperty("requestKey").GetString()).Should().Equal("k1");
        review.EnumerateArray().Single().TryGetProperty("resolveNote", out _).Should().BeFalse("a review row carries no consent claim; a note follows only a refused resolve");

        // The other intent ends before any read re-evaluates k1: the held one still blocks a new cash-out.
        Read(await Controller("user-1", On).VoidWithdrawal("k2", default)).Body.GetProperty("outcome").GetString().Should().Be("voided");
        var third = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k3", AmountMinorUnits = 500 }, default));
        third.Status.Should().Be(400);
        third.Body.GetProperty("message").GetString().Should().Be(CashOutIntentStore.InFlightMessage);
        _node.Posts.Select(post => post.Key).Should().Equal("k1", "k2");

        // The next read lets the node's cash-out take the open slot again.
        await Controller("user-1", On).GetWithdrawals(default);

        var reopened = Intents("user-1").Single(row => row.requestKey == "k1");
        (reopened.state, reopened.failureCode).Should().Be((CashOutIntentState.SUBMITTED, (string?)null));
    }

    private async Task CreateOpenIntentIndexAsync()
    {
        await using var db = NewContext();
        await db.Database.ExecuteSqlRawAsync(
            $"CREATE UNIQUE INDEX \"{CashOutIntentStore.OpenIntentIndexName}\" ON \"CashOutIntent\" (\"userId\") WHERE state NOT IN ('PAID', 'FAILED', 'VOIDED', 'REVERSED')");
    }

    [PostgresFact]
    public async Task AnOpenRowThatCommitsBesideAnAdmission_OutsideTheMemberLock_IsAnsweredAsAlreadyInProgress_NotAServerError()
    {
        await CreateOpenIntentIndexAsync();
        var now = DateTime.UtcNow;
        await using var rival = NewContext();
        await using var rivalTransaction = await rival.Database.BeginTransactionAsync();
        rival.CashOutIntents.Add(new CashOutIntent
        {
            id = "rival", userId = "user-1", avatarId = AvatarOf("user-1").ToString(), requestKey = "rival", amountMinorUnits = 100,
            currencyCode = "USD", state = CashOutIntentState.PENDING, createdAt = now, updatedAt = now,
        });
        await rival.SaveChangesAsync();

        // The admission's check cannot see the uncommitted rival, so its insert waits on the index, then collides when the rival commits.
        var admission = Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);
        await WaitForAnInsertBlockedOnALockAsync();
        await rivalTransaction.CommitAsync();
        var reply = Read(await admission);

        reply.Status.Should().Be(400);
        reply.Body.GetProperty("message").GetString().Should().Be(CashOutIntentStore.InFlightMessage);
        Intents("user-1").Select(row => row.requestKey).Should().Equal("rival");
        _node.Posts.Should().BeEmpty("the refused admission never reached the node");
    }

    [PostgresFact]
    public async Task AnAdmissionWhoseRivalOpenRowIsGoneByTheReread_IsRetriedOnceUnderTheLock_NotRethrown()
    {
        await using var context = NewContext();
        var faulting = new FaultingUnitOfWork(new UnitOfWork(context), new FakeUniqueViolation(CashOutIntentStore.OpenIntentIndexName));
        var store = new CashOutIntentStore(new Repository<CashOutIntent>(context), faulting, new CashOutIntentLock(context), _clock, Microsoft.Extensions.Logging.Abstractions.NullLogger<CashOutIntentStore>.Instance, _policy);

        var admission = await store.AdmitAsync("user-1", AvatarOf("user-1"), "k1", 500, default);

        admission.Kind.Should().Be(CashOutAdmissionKind.Created);
        Intents("user-1").Select(row => row.requestKey).Should().Equal("k1");
    }

    [PostgresFact]
    public async Task AUniqueViolationOnAnotherIndex_IsNotMistakenForTheOpenIntentConflict_AndSurfaces()
    {
        await using var context = NewContext();
        var faulting = new FaultingUnitOfWork(new UnitOfWork(context), new FakeUniqueViolation("CashOutIntent_userId_requestKey_key"));
        var store = new CashOutIntentStore(new Repository<CashOutIntent>(context), faulting, new CashOutIntentLock(context), _clock, Microsoft.Extensions.Logging.Abstractions.NullLogger<CashOutIntentStore>.Instance, _policy);

        var act = () => store.AdmitAsync("user-1", AvatarOf("user-1"), "k1", 500, default);

        await act.Should().ThrowAsync<DbUpdateException>();
        Intents("user-1").Should().BeEmpty();
    }

    /// <summary>What Npgsql's PostgresException exposes: SQLSTATE 23505 and the violated constraint or index name.</summary>
    private sealed class FakeUniqueViolation(string constraintName) : System.Data.Common.DbException("duplicate key value violates unique constraint")
    {
        public override string SqlState => "23505";
        public string ConstraintName { get; } = constraintName;
    }

    /// <summary>The real unit of work, except the first save fails with the given database fault (the process edge).</summary>
    private sealed class FaultingUnitOfWork(IUnitOfWork inner, System.Data.Common.DbException fault) : IUnitOfWork
    {
        private bool _failed;
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (_failed)
                return inner.SaveChangesAsync(cancellationToken);
            _failed = true;
            throw new DbUpdateException("save failed", fault);
        }

        public Task BeginTransactionAsync(CancellationToken cancellationToken = default) => inner.BeginTransactionAsync(cancellationToken);
        public Task CommitTransactionAsync(CancellationToken cancellationToken = default) => inner.CommitTransactionAsync(cancellationToken);
        public Task RollbackTransactionAsync(CancellationToken cancellationToken = default) => inner.RollbackTransactionAsync(cancellationToken);
        public void ClearTrackedChanges() => inner.ClearTrackedChanges();
        public void MarkPersisted(object entity, params string[] writtenProperties) => inner.MarkPersisted(entity, writtenProperties);
        public void Dispose() => inner.Dispose();
    }

    [PostgresFact]
    public async Task EveryResolveAttempt_RefusedOrAccepted_LeavesOneAuditLineWithIntentMemberAdminOutcomeReasonAndCorrelation()
    {
        _node.Script.Enqueue(Behaviour.Unavailable503);
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);
        var stuck = Intents("user-1").Single().id;
        await Controller("user-2", On).Withdraw(new WithdrawRequestDto { RequestKey = "k9", AmountMinorUnits = 500 }, default);
        var settled = Intents("user-2").Single().id;
        _node.Rows.Single(row => row.Key == "k9").Status = "Paid";
        await Controller("user-2", On).GetWithdrawals(default);

        await EnsureAdminHostAsync(On);
        _node.VoidForbidden = true;
        await AdminSendAsync(HttpMethod.Post, ResolveRoute(stuck), Admin, AdminRole, true, """{"reason":"node-refused-case"}""", "corr-node");
        await AdminSendAsync(HttpMethod.Post, ResolveRoute(settled), Admin, AdminRole, true, """{"reason":"settled-case"}""", "corr-settled");
        await AdminSendAsync(HttpMethod.Post, ResolveRoute("no-such-intent"), Admin, AdminRole, true, """{"reason":"missing-case"}""", "corr-missing");
        await StopAdminHostAsync();
        await EnsureAdminHostAsync(On with { CashOut = false });
        await AdminSendAsync(HttpMethod.Post, ResolveRoute(stuck), Admin, AdminRole, true, """{"reason":"off-case"}""", "corr-off");

        string Line(string reason) => _logs.Lines.Single(entry => entry.Contains("resolved by admin", StringComparison.Ordinal) && entry.Contains(reason, StringComparison.Ordinal));
        Line("node-refused-case").Should().Contain(stuck).And.Contain("user-1").And.Contain(Admin).And.Contain("unresolved").And.Contain("corr-node");
        Line("settled-case").Should().Contain(settled).And.Contain("user-2").And.Contain(Admin).And.Contain("refused-already-settled").And.Contain("corr-settled");
        Line("missing-case").Should().Contain("no-such-intent").And.Contain(Admin).And.Contain("refused-not-found").And.Contain("corr-missing");
        Line("off-case").Should().Contain(stuck).And.Contain(Admin).And.Contain("refused-switch-off").And.Contain("corr-off");
    }

    private async Task WaitForAnInsertBlockedOnALockAsync()
    {
        await using var probe = await _source!.OpenConnectionAsync();
        for (var attempt = 0; attempt < 100; attempt++)
        {
            await using var command = probe.CreateCommand();
            command.CommandText = "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'";
            if ((long)(await command.ExecuteScalarAsync())! > 0)
                return;
            await Task.Delay(50);
        }

        throw new InvalidOperationException("The admission never blocked on the rival row.");
    }

    // -- attempt bound ----------------------------------------------------------------------------------

    [PostgresFact]
    public async Task EachSendIsCountedBeforeItGoesOut_ReadsInsideTheBackoffDoNotCount_AndAtTheBoundTheIntentGoesToReviewWithNoMoreSends()
    {
        _policy = Policy with { MaximumAttempts = 3 };
        _node.Always = Behaviour.TimeoutAfterCreate;
        var seenAtSend = new List<int>();
        _node.OnPost = () => seenAtSend.AddRange(Intents("user-1").Select(row => row.attemptCount));
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);

        _clock.Advance(TimeSpan.FromMinutes(5));
        await Controller("user-1", On).GetWithdrawals(default);
        _clock.Advance(TimeSpan.FromMinutes(1));
        await Controller("user-1", On).GetWithdrawals(default);
        Intents("user-1").Single().attemptCount.Should().Be(2, "a read inside the backoff sends nothing and counts nothing");
        _clock.Advance(TimeSpan.FromMinutes(5));
        await Controller("user-1", On).GetWithdrawals(default);
        _clock.Advance(TimeSpan.FromMinutes(10));
        var atBound = Read(await Controller("user-1", On).GetWithdrawals(default));

        seenAtSend.Should().Equal([1, 2, 3], "the count is durable before each send leaves");
        _node.Posts.Should().HaveCount(3, "the fourth due check stops at the bound instead of sending");
        var stored = Intents("user-1").Single();
        (stored.state, stored.failureCode, stored.attemptCount).Should().Be((CashOutIntentState.PENDING, CashOutIntentCodes.NeedsReview, 3));
        atBound.Body[0].GetProperty("status").GetString().Should().Be("NeedsReview");

        var replay = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default));
        replay.Body.GetProperty("code").GetString().Should().Be("needs_review");
        replay.Body.GetProperty("message").GetString().Should().Be(CashOutIntentStore.NeedsReviewMessage);
        _node.Posts.Should().HaveCount(3, "a replay of an intent under review answers from the record");
    }

    // -- operator resolve -------------------------------------------------------------------------------

    [PostgresFact]
    public async Task AnAdminResolvesAnotherMembersStuckIntent_ThroughTheNodesRevealedRow_ActorFromTheSignatureNotTheBody_AndTheLogSaysWhoWhatWhy()
    {
        await EnsureAdminHostAsync(On);
        _node.Script.Enqueue(Behaviour.TimeoutAfterCreate);
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);
        var intentId = Intents("user-1").Single().id;

        var byAnotherMember = Read(await Controller("user-2", On).VoidWithdrawal("k1", default));
        byAnotherMember.Body.GetProperty("outcome").GetString().Should().Be("voided", "the member route only ever acts for its own member's account");
        Intents("user-1").Single().state.Should().Be(CashOutIntentState.PENDING, "no member can void another member's intent");

        var reply = await AdminSendAsync(HttpMethod.Post, ResolveRoute(intentId), Admin, AdminRole, adminKey: true,
            JsonSerializer.Serialize(new { reason = "Node confirmed by phone", actor = "someone-else", userId = "user-2" }), "ops-ticket-4821");

        reply.Status.Should().Be(HttpStatusCode.OK);
        reply.Json.GetProperty("outcome").GetString().Should().Be("revealed");
        var stored = Intents("user-1").Single();
        (stored.state, stored.nodeIntentId).Should().Be((CashOutIntentState.SUBMITTED, _node.Rows.Single(row => row.Key == "k1").Id));
        var line = _logs.Lines.Single(entry => entry.Contains("resolved by admin", StringComparison.Ordinal));
        line.Should().Contain(intentId).And.Contain("user-1").And.Contain(Admin).And.Contain("revealed")
            .And.Contain("Node confirmed by phone").And.Contain("ops-ticket-4821").And.NotContain("someone-else");
    }

    [PostgresFact]
    public async Task AnAdminVoidEndsAnIntentOnlyOnTheNodesAnswer_AndANodeThatDoesNotAnswerLeavesItUnchanged()
    {
        await EnsureAdminHostAsync(On);
        _node.Script.Enqueue(Behaviour.Unavailable503);
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);
        var intentId = Intents("user-1").Single().id;

        _node.VoidDown = true;
        var silent = await AdminSendAsync(HttpMethod.Post, ResolveRoute(intentId), Admin, AdminRole, true, """{"reason":"Support ticket 7"}""");

        silent.Status.Should().Be(HttpStatusCode.Conflict);
        silent.Json.GetProperty("code").GetString().Should().Be("unconfirmed");
        Intents("user-1").Single().state.Should().Be(CashOutIntentState.PENDING, "no node answer, no void");

        _node.VoidDown = false;
        var answered = await AdminSendAsync(HttpMethod.Post, ResolveRoute(intentId), Admin, AdminRole, true, """{"reason":"Support ticket 7"}""");

        answered.Status.Should().Be(HttpStatusCode.OK);
        answered.Json.GetProperty("outcome").GetString().Should().Be("voided");
        Intents("user-1").Single().state.Should().Be(CashOutIntentState.VOIDED);
        var next = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k2", AmountMinorUnits = 500 }, default));
        next.Status.Should().Be(200, "a voided intent frees the member");
    }

    [PostgresFact]
    public async Task AnAdminResolveRefusedForWithdrawnConsent_SaysConsent_ButAPlainForbiddenDoesNot_AndTheReviewRowCarriesNoNote()
    {
        await EnsureAdminHostAsync(On);
        _node.Script.Enqueue(Behaviour.Unavailable503);
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);
        var intentId = Intents("user-1").Single().id;

        _node.VoidConsentRequired = true;
        var consent = await AdminSendAsync(HttpMethod.Post, ResolveRoute(intentId), Admin, AdminRole, true, """{"reason":"Support ticket 9"}""");
        _node.VoidConsentRequired = false;
        _node.VoidForbidden = true;
        var forbidden = await AdminSendAsync(HttpMethod.Post, ResolveRoute(intentId), Admin, AdminRole, true, """{"reason":"Support ticket 9"}""");

        consent.Status.Should().Be(HttpStatusCode.Conflict);
        consent.Json.GetProperty("error").GetString().Should().Be(AdminCashOutIntentsController.ConsentWithdrawnMessage);
        forbidden.Status.Should().Be(HttpStatusCode.Conflict);
        forbidden.Json.GetProperty("error").GetString().Should().Be(AdminCashOutIntentsController.NodeRefusedMessage)
            .And.NotContain("consent is withdrawn");
        Intents("user-1").Single().state.Should().Be(CashOutIntentState.PENDING);
    }

    [PostgresFact]
    public async Task TheMemberVoidRouteIsRefusedWhileCashOutIsSwitchedOff_AndNeverReachesTheNode()
    {
        _node.Script.Enqueue(Behaviour.Unavailable503);
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);

        var reply = Read(await Controller("user-1", On with { CashOut = false }).VoidWithdrawal("k1", default));

        reply.Status.Should().Be(403);
        reply.Body.GetProperty("code").GetString().Should().Be("payments_not_configured");
        _node.Voids.Should().BeEmpty();
        Intents("user-1").Single().state.Should().Be(CashOutIntentState.PENDING);
    }

    [PostgresFact]
    public async Task ResolveRefusesWithoutAReason_ForASettledOrUnknownIntent_AndWhenCashOutIsSwitchedOff_AndNeverAsksTheNode()
    {
        _node.Script.Enqueue(Behaviour.Unavailable503);
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);
        var stuck = Intents("user-1").Single().id;
        await Controller("user-2", On).Withdraw(new WithdrawRequestDto { RequestKey = "k9", AmountMinorUnits = 500 }, default);
        var settled = Intents("user-2").Single().id;
        _node.Rows.Single(row => row.Key == "k9").Status = "Paid";
        await Controller("user-2", On).GetWithdrawals(default);
        Intents("user-2").Single().state.Should().Be(CashOutIntentState.PAID);

        await EnsureAdminHostAsync(On);
        var noReason = await AdminSendAsync(HttpMethod.Post, ResolveRoute(stuck), Admin, AdminRole, true, """{"reason":"  "}""");
        var settledRefusal = await AdminSendAsync(HttpMethod.Post, ResolveRoute(settled), Admin, AdminRole, true, """{"reason":"why"}""");
        var unknown = await AdminSendAsync(HttpMethod.Post, ResolveRoute("no-such-intent"), Admin, AdminRole, true, """{"reason":"why"}""");
        await StopAdminHostAsync();
        await EnsureAdminHostAsync(On with { CashOut = false });
        var off = await AdminSendAsync(HttpMethod.Post, ResolveRoute(stuck), Admin, AdminRole, true, """{"reason":"why"}""");

        (noReason.Status, settledRefusal.Status, unknown.Status, off.Status)
            .Should().Be((HttpStatusCode.BadRequest, HttpStatusCode.Conflict, HttpStatusCode.NotFound, HttpStatusCode.Forbidden));
        off.Json.GetProperty("code").GetString().Should().Be("payments_not_configured");
        _node.Voids.Should().BeEmpty("every refusal happens before the node is asked");
        Intents("user-1").Single().state.Should().Be(CashOutIntentState.PENDING);
    }

    [PostgresFact]
    public async Task CallersWhoAreNotVerifiedAdministrators_CannotResolveOrReadTheReview()
    {
        await EnsureAdminHostAsync(On);
        _node.Script.Enqueue(Behaviour.Unavailable503);
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);
        var intentId = Intents("user-1").Single().id;

        var member = await AdminSendAsync(HttpMethod.Post, ResolveRoute(intentId), "user-1", "INDIVIDUAL", true, """{"reason":"mine"}""");
        var noAdminKey = await AdminSendAsync(HttpMethod.Post, ResolveRoute(intentId), Admin, AdminRole, false, """{"reason":"x"}""");
        var memberReview = await AdminSendAsync(HttpMethod.Get, ReviewRoute, "user-1", "INDIVIDUAL", true, null);

        (member.Status, noAdminKey.Status, memberReview.Status)
            .Should().Be((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden));
        _node.Voids.Should().BeEmpty();
        Intents("user-1").Single().state.Should().Be(CashOutIntentState.PENDING);
    }

    [PostgresFact]
    public async Task TheReviewReadIsCapped_OldestFirst()
    {
        var now = DateTime.UtcNow;
        await using (var db = NewContext())
        {
            // Inserted in scrambled id order with one shared createdAt: only the id tie-break can produce the expected order.
            for (var step = 0; step <= CashOutIntentStore.ReviewReadLimit; step++)
            {
                var index = step * 73 % (CashOutIntentStore.ReviewReadLimit + 1);
                db.CashOutIntents.Add(new CashOutIntent
                {
                    id = $"intent-{index:D3}", userId = "user-1", avatarId = AvatarOf("user-1").ToString(), requestKey = $"key-{index:D3}",
                    amountMinorUnits = 100, currencyCode = "USD", state = CashOutIntentState.PENDING, failureCode = CashOutIntentCodes.NeedsReview,
                    createdAt = now, updatedAt = now,
                });
            }

            await db.SaveChangesAsync();

            // Rewriting the low ids moves their row versions to the end of the heap, so an unordered scan would meet them last.
            await db.CashOutIntents.Where(row => string.Compare(row.id, "intent-100") < 0).ExecuteUpdateAsync(set => set.SetProperty(row => row.attemptCount, 1));
        }

        var rows = await ReviewRows();

        rows.GetArrayLength().Should().Be(CashOutIntentStore.ReviewReadLimit);
        rows[0].GetProperty("requestKey").GetString().Should().Be("key-000");
        rows.EnumerateArray().Select(row => row.GetProperty("requestKey").GetString()).Should().NotContain("key-200", "the tie-break keeps the lowest ids");
    }

    [PostgresFact]
    public async Task AResolveRouteIdWithANewline_IsRefusedWithoutEverReachingALogLine()
    {
        await EnsureAdminHostAsync(On);

        var reply = await AdminSendAsync(HttpMethod.Post, ResolveRoute("abc%0AForgedLine"), Admin, AdminRole, true, """{"reason":"why"}""");

        reply.Status.Should().Be(HttpStatusCode.NotFound);
        _logs.Lines.Where(line => line.StartsWith("Cash-out intent", StringComparison.Ordinal)).Should().NotContain(line => line.Contains("ForgedLine", StringComparison.Ordinal));
        _logs.Lines.Should().Contain(line => line.Contains("refused-malformed-id", StringComparison.Ordinal));
    }

    // -- the host: the production auth pipeline over the real service graph ---------------------------------

    private static string ResolveRoute(string intentId) => $"/api/admin/cash-out-intents/{intentId}/resolve";

    private async Task EnsureAdminHostAsync(MoneySwitches switches)
    {
        if (_adminApp is not null)
            return;
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(_logs);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ApiKey:Key"] = ServiceKey, ["AdminApiKey:Key"] = AdminKey, ["ActorAssertion:HmacKey"] = ActorKey,
        });
        builder.Services.AddSingleton<ConcurrentDictionary<string, byte>>();
        builder.Services.AddScoped<IActorAssertionReplayLedger, InMemoryReplayLedger>();
        builder.Services.AddSingleton(switches);
        builder.Services.AddScoped(_ => NewContext());
        builder.Services.AddScoped(provider =>
        {
            var service = NewService(provider.GetRequiredService<ArdaNovaDbContext>(), out var store);
            return new ServiceGraph(service, store);
        });
        builder.Services.AddScoped(provider => provider.GetRequiredService<ServiceGraph>().Store);
        builder.Services.AddScoped<ICashOutService>(provider => provider.GetRequiredService<ServiceGraph>().Service);
        builder.Services.AddControllers(options => options.AddArdaNovaEndpointPolicies())
            .ConfigureApplicationPartManager(manager =>
            {
                manager.ApplicationParts.Add(new AssemblyPart(typeof(AdminCashOutIntentsController).Assembly));
                manager.FeatureProviders.Add(new OnlyController());
            })
            .AddArdaNovaErrorEnvelope();
        builder.Services.AddArdaNovaAuthentication();
        builder.Services.AddArdaNovaAuthorization();
        _adminApp = builder.Build();
        _adminApp.UseCorrelationId();
        _adminApp.UseExceptionHandling();
        _adminApp.UseApiKeyAuthentication();
        _adminApp.UseActorAssertions();
        _adminApp.UseAuthorization();
        _adminApp.MapControllers();
        await _adminApp.StartAsync();
        _adminClient = new HttpClient { BaseAddress = new Uri(_adminApp.Urls.First()) };
    }

    private async Task StopAdminHostAsync()
    {
        _adminClient?.Dispose();
        _adminClient = null;
        if (_adminApp is not null)
        {
            await _adminApp.StopAsync();
            await _adminApp.DisposeAsync();
            _adminApp = null;
        }
    }

    private async Task<AdminReply> AdminSendAsync(
        HttpMethod method, string target, string? actor, string? role, bool adminKey, string? body, string? correlationId = null)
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
        if (correlationId is not null) request.Headers.Add(CorrelationIdMiddleware.HeaderName, correlationId);
        if (actor is not null)
            request.Headers.Add(ActorAssertionMiddleware.HeaderName, Sign(actor, role ?? "INDIVIDUAL", method.Method, Uri.UnescapeDataString(target), contentType, bytes));
        var response = await _adminClient!.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return new AdminReply(response.StatusCode, string.IsNullOrWhiteSpace(text) ? default : JsonDocument.Parse(text).RootElement.Clone());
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

    private sealed record AdminReply(HttpStatusCode Status, JsonElement Json);

    /// <summary>The service and the store it was built with, so the controller and the service share one unit of work.</summary>
    private sealed record ServiceGraph(PayoutService Service, CashOutIntentStore Store);

    private sealed class OnlyController : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            feature.Controllers.Clear();
            feature.Controllers.Add(typeof(AdminCashOutIntentsController).GetTypeInfo());
        }
    }

    private sealed class InMemoryReplayLedger(ConcurrentDictionary<string, byte> consumed) : IActorAssertionReplayLedger
    {
        public Task<ActorAssertionReplayClaim> TryConsumeAsync(ActorAssertionReplayEntry entry, CancellationToken ct = default)
            => Task.FromResult(consumed.TryAdd(entry.Jti, 0) ? ActorAssertionReplayClaim.Consumed : ActorAssertionReplayClaim.Replay);
    }

    /// <summary>Records every formatted log line the host writes.</summary>
    private sealed class LogCapture : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _lines = new();
        public IReadOnlyCollection<string> Lines => _lines;
        public ILogger CreateLogger(string categoryName) => new Capture(_lines);
        public void Dispose() { }

        private sealed class Capture(ConcurrentQueue<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => lines.Enqueue(formatter(state, exception));
        }
    }
}
