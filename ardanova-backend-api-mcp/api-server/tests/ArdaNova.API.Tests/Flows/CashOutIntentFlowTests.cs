using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ArdaNova.API.Controllers;
using ArdaNova.Application;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure;
using ArdaNova.Infrastructure.Azoa;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Repositories;
using ArdaNova.Infrastructure.UnitOfWork;
using MapsterMapper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Npgsql.NameTranslation;

namespace ArdaNova.API.Tests.Flows;

/// <summary>
/// A member's cash-out through the real controller, service and EF on Postgres, with only the AZOA HTTP edge faked
/// (<see cref="FakeNode"/>, modelled on the node's off-ramp: AZOA OffRampService.cs:353 keys a cash-out by subject + key,
/// :390 replays an existing row verbatim, :1255 refuses with INVALID_REQUEST). See Implementations/AGENTS.md §Cash-out intent.
/// </summary>
[Trait("Category", "Database")]
public sealed partial class CashOutIntentFlowTests : IAsyncLifetime
{
    private static readonly MoneySwitches On = new(true, true, true, true, true);
    private static readonly CashOutIntentPolicy Policy = new(TimeSpan.FromHours(1), TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(10));

    private CashOutIntentPolicy _policy = Policy;
    private readonly TestClock _clock = new();
    private readonly FakeNode _node = new();
    private bool _consentWithdrawn;
    private bool _ineligible;
    private readonly List<ArdaNovaDbContext> _contexts = [];
    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _source;

    public async Task InitializeAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(PostgresTestServer.ConnectionString!)
            { Database = "ardanova_w3_cashout_" + Guid.NewGuid().ToString("N")[..8] };
        var enums = typeof(AllocationStatus).Assembly.GetTypes().Where(t => t.IsEnum && t.Namespace == "ArdaNova.Domain.Models.Enums").ToList();
        var translator = new NpgsqlNullNameTranslator();
        var source = new NpgsqlDataSourceBuilder(connection.ConnectionString);
        foreach (var type in enums) source.MapEnum(type, type.Name, translator);
        _source = source.Build();
        _options = new DbContextOptionsBuilder<ArdaNovaDbContext>().UseNpgsql(_source, pg =>
        {
            foreach (var type in enums) pg.MapEnum(type, type.Name, "public", translator);
        }).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)).Options;

        await using var db = NewContext();
        await db.Database.EnsureCreatedAsync();
        var now = DateTime.UtcNow;
        foreach (var id in new[] { "user-1", "user-2", "user-3", "user-4", "user-5", "user-6" })
            db.Users.Add(new User { id = id, email = id + "@example.test", azoaAvatarId = AvatarOf(id).ToString(), createdAt = now, updatedAt = now });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await StopAdminHostAsync();
        foreach (var context in _contexts) await context.DisposeAsync();
        if (_options is not null)
            await using (var db = NewContext()) await db.Database.EnsureDeletedAsync();
        if (_source is not null) await _source.DisposeAsync();
    }

    // -- flows -------------------------------------------------------------------------------------

    [PostgresFact]
    public async Task Request_WritesThePendingIntentBeforeTheNodeIsAsked_ThenAdoptsTheNodeReference_AndTheMemberReadsItThroughToPaid()
    {
        var seenAtCall = new List<(CashOutIntentState State, string Key, long Amount, string? NodeId)>();
        _node.OnPost = () => seenAtCall.AddRange(Intents("user-1").Select(row => (row.state, row.requestKey, row.amountMinorUnits, row.nodeIntentId)));

        var reply = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default));

        reply.Status.Should().Be(200);
        seenAtCall.Should().ContainSingle().Which.Should().Be((CashOutIntentState.PENDING, "k1", 500L, (string?)null),
            "the intent is durable, with the key and amount, before the node hears of it");
        var stored = Intents("user-1").Single();
        (stored.state, stored.nodeIntentId, stored.nodeStatus).Should().Be((CashOutIntentState.SUBMITTED, _node.Rows.Single().Id, "Requested"));
        reply.Body.GetProperty("id").GetString().Should().Be(stored.nodeIntentId);
        reply.Body.GetProperty("intentState").GetString().Should().Be("submitted");

        _node.Rows.Single().Status = "Paid";
        var history = Read(await Controller("user-1", On).GetWithdrawals(default));

        history.Body.GetArrayLength().Should().Be(1, "the node's row and the intent are one cash-out");
        history.Body[0].GetProperty("status").GetString().Should().Be("Paid");
        history.Body[0].GetProperty("intentState").GetString().Should().Be("paid");
        var paid = Intents("user-1").Single();
        (paid.state, paid.resolvedAt is not null, paid.paidAt is not null).Should().Be((CashOutIntentState.PAID, true, true));
    }

    [PostgresFact]
    public async Task ABlankKey_IsMintedByTheServer_AndTheNodeSeesExactlyTheStoredKey()
    {
        var reply = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "", AmountMinorUnits = 500 }, default));

        reply.Status.Should().Be(200);
        var key = Intents("user-1").Single().requestKey;
        key.Should().StartWith("cashout-");
        _node.Posts.Should().ContainSingle().Which.Key.Should().Be(key);
    }

    [PostgresFact]
    public async Task AnUnansweredRequest_LeavesTheIntentOpen_AndRetryingWithTheSameKeyReplaysItSoTheNodeHoldsOneCashOut()
    {
        _node.Script.Enqueue(Behaviour.Unavailable503);

        var first = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default));

        first.Status.Should().Be(503);
        first.Body.GetProperty("code").GetString().Should().Be("unconfirmed");
        first.Body.GetProperty("message").GetString().Should().NotContain("nothing was sent", "an unanswered request may follow an admitted payout");
        Intents("user-1").Single().state.Should().Be(CashOutIntentState.PENDING);

        var pending = Read(await Controller("user-1", On).GetWithdrawals(default));
        pending.Body.GetArrayLength().Should().Be(1);
        pending.Body[0].GetProperty("status").GetString().Should().Be("Pending");
        pending.Body[0].GetProperty("statusMessage").GetString().Should().Be(CashOutIntentStore.PendingMessage);
        _node.Posts.Should().HaveCount(1, "a read inside the backoff does not re-send");

        var retry = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default));

        retry.Status.Should().Be(200);
        _node.Posts.Select(post => post.Key).Should().Equal(["k1", "k1"], "the retry replays the stored key");
        _node.Rows.Should().ContainSingle("one cash-out exists on the node");
        var stored = Intents("user-1").Single();
        (stored.state, stored.nodeIntentId).Should().Be((CashOutIntentState.SUBMITTED, _node.Rows.Single().Id));
    }

    [PostgresFact]
    public async Task AReadAfterTheBackoff_ReplaysTheStoredKey_AndHistoryShowsOneCashOut()
    {
        _node.Script.Enqueue(Behaviour.TimeoutAfterCreate);
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);

        var beforeReplay = Read(await Controller("user-1", On).GetWithdrawals(default));
        beforeReplay.Body.GetArrayLength().Should().Be(1, "the node's row and the unanswered intent are one cash-out, not two");
        beforeReplay.Body[0].GetProperty("intentState").GetString().Should().Be("pending");
        _node.Posts.Should().ContainSingle("a read inside the backoff does not re-send");

        _clock.Advance(TimeSpan.FromSeconds(30));
        var history = Read(await Controller("user-1", On).GetWithdrawals(default));

        history.Body.GetArrayLength().Should().Be(1);
        history.Body[0].GetProperty("intentState").GetString().Should().Be("submitted");
        _node.Posts.Select(post => post.Key).Should().Equal("k1", "k1");
        _node.Rows.Should().ContainSingle();
        Intents("user-1").Single().nodeIntentId.Should().Be(_node.Rows.Single().Id);
    }

    [PostgresFact]
    public async Task ANewKeyWhileOneIsUnresolved_IsDeclinedAsDefinite_WithNoSecondIntentAndNoSecondCall_AndAvailabilitySaysSo()
    {
        _node.Script.Enqueue(Behaviour.TimeoutAfterCreate);
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);

        var clearedBrowser = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k2", AmountMinorUnits = 500 }, default));
        var sameKeyOtherAmount = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 900 }, default));
        var availability = Read(await Controller("user-1", On).GetWithdrawAvailability(default));

        clearedBrowser.Status.Should().Be(400);
        clearedBrowser.Body.GetProperty("code").GetString().Should().Be("definite");
        clearedBrowser.Body.GetProperty("message").GetString().Should().Be(CashOutIntentStore.InFlightMessage);
        sameKeyOtherAmount.Status.Should().Be(409);
        sameKeyOtherAmount.Body.GetProperty("code").GetString().Should().Be("finished");
        Intents("user-1").Should().ContainSingle();
        _node.Posts.Should().ContainSingle("neither refused request reached the node");
        availability.Body.GetProperty("available").GetBoolean().Should().BeFalse("availability agrees with what admission will do");
        availability.Body.GetProperty("statusMessage").GetString().Should().Be(CashOutIntentStore.InFlightMessage);
    }

    [PostgresFact]
    public async Task ConcurrentRequestsFromOneMember_WithDifferentKeys_WriteOneIntentAndMakeOneNodeCall()
    {
        _node.Delay = TimeSpan.FromMilliseconds(150);
        var members = new[] { "user-1", "user-2", "user-3", "user-4", "user-5", "user-6" };

        var replies = await Task.WhenAll(members.SelectMany(member => new[] { "a", "b" }.Select(async suffix =>
            Read(await Controller(member, On).Withdraw(new WithdrawRequestDto { RequestKey = $"{member}-{suffix}", AmountMinorUnits = 500 }, default)))));

        foreach (var member in members)
            Intents(member).Should().ContainSingle($"{member} has one unresolved cash-out, not two");
        _node.Posts.Should().HaveCount(members.Length, "one node call per member");
        replies.Count(reply => reply.Status == 200).Should().Be(members.Length);
        replies.Count(reply => reply.Status == 400 && reply.Body.GetProperty("code").GetString() == "definite").Should().Be(members.Length);
    }

    [PostgresFact]
    public async Task ADefiniteRefusal_IsStoredAsRefused_TheMemberReadsAPlainSentence_TheKeyReplaysTheRefusal_AndANewKeyIsNotBlocked()
    {
        _node.Script.Enqueue(Behaviour.Refuse400);

        var refused = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default));

        refused.Status.Should().Be(400);
        refused.Body.GetProperty("code").GetString().Should().Be("definite");
        var stored = Intents("user-1").Single();
        (stored.state, stored.failureCode, stored.resolvedAt is not null).Should().Be((CashOutIntentState.FAILED, "INVALID_REQUEST", true));

        var history = Read(await Controller("user-1", On).GetWithdrawals(default));
        history.Body[0].GetProperty("status").GetString().Should().Be("Refused");
        var sentence = history.Body[0].GetProperty("statusMessage").GetString()!;
        sentence.Should().Be(CashOutIntentStore.RefusedMessage);
        sentence.Should().NotMatchRegex("[A-Z]{3,}_|/api/", "codes are data, messages are copy");

        var replay = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default));
        replay.Status.Should().Be(400);
        _node.Posts.Should().ContainSingle("the stored refusal answers the replay");

        var fresh = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k2", AmountMinorUnits = 500 }, default));
        fresh.Status.Should().Be(200);
        Intents("user-1").Should().HaveCount(2);
    }

    public static TheoryData<Behaviour> AmbiguousAnswers => new()
    {
        Behaviour.Unavailable503, Behaviour.Conflict409NoCode, Behaviour.Unrecognised400, Behaviour.NoCode400,
        Behaviour.Forbidden403, Behaviour.NotFound404, Behaviour.TimeoutAfterCreate, Behaviour.Unauthorized401,
    };

    [PostgresTheory]
    [MemberData(nameof(AmbiguousAnswers))]
    public async Task AnythingButARecognisedDefiniteRefusal_StaysUnresolved_AndIsNeverReportedAsNothingSent(Behaviour answer)
    {
        _node.Script.Enqueue(answer);

        var reply = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default));

        reply.Status.Should().NotBe(200);
        reply.Body.GetProperty("code").GetString().Should().NotBe("definite", "the key is only released on a definite refusal");
        reply.Body.GetProperty("message").GetString().Should().NotContain("nothing was sent");
        var stored = Intents("user-1").Single();
        (stored.state, stored.failureCode, stored.resolvedAt).Should().Be((CashOutIntentState.PENDING, (string?)null, (DateTime?)null));
    }

    [PostgresFact]
    public async Task ARecognisedGateRefusal_ClosesTheIntentAsRefused_TheMemberGetsTheTypedSentence_AndNothingIsRetried()
    {
        _node.Script.Enqueue(Behaviour.Forbidden403Gate);

        var refused = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default));

        refused.Status.Should().Be(403);
        refused.Body.GetProperty("code").GetString().Should().Be("setup_required", "the real node says only FORBIDDEN, never which gate");
        refused.Body.GetProperty("message").GetString().Should().Be(CashOutIntentStore.GateRefusedMessage);
        var stored = Intents("user-1").Single();
        (stored.state, stored.failureCode).Should().Be((CashOutIntentState.FAILED, "FORBIDDEN"));
        var free = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k2", AmountMinorUnits = 500 }, default));
        free.Status.Should().Be(200, "a closed first-send refusal does not block the member");

        _clock.Advance(TimeSpan.FromMinutes(30));
        var replay = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default));
        await Controller("user-1", On).GetWithdrawals(default);

        replay.Status.Should().Be(403);
        _node.Posts.Should().HaveCount(2, "the closed intent was not re-sent; only the member's new request k2 reached the node");
        _node.Posts.Count(post => post.Key == "k1").Should().Be(1);
    }

    [PostgresFact]
    public async Task AGateRefusalOnAReplay_NeverClosesTheIntent_SoACashOutTheNodeAlreadyHoldsCannotBePaidTwice()
    {
        _node.Script.Enqueue(Behaviour.TimeoutAfterCreate);
        _node.Script.Enqueue(Behaviour.Forbidden403Gate);
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);

        var replay = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default));
        var second = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k2", AmountMinorUnits = 500 }, default));

        replay.Status.Should().Be(403);
        replay.Body.GetProperty("message").GetString().Should().Be(CashOutIntentStore.GateOpenMessage).And.NotContain("nothing was sent");
        Intents("user-1").Single().state.Should().Be(CashOutIntentState.PENDING);
        second.Status.Should().Be(400);
        second.Body.GetProperty("message").GetString().Should().Be(CashOutIntentStore.InFlightMessage);
        _node.Rows.Should().ContainSingle("the node holds exactly one cash-out");
        _node.Posts.Should().HaveCount(2, "the second request never reached the node");
    }

    [PostgresFact]
    public async Task ARefusalTheNodeIssuesBeforeItsKeyLookup_NeverClosesAnIntentOnAReplay_SoALandedCashOutIsNotReportedAsNotSent()
    {
        // First send lands but times out; the member's payout account then fails the node's readiness check (400 INVALID_REQUEST, pre-lookup).
        _node.Script.Enqueue(Behaviour.TimeoutAfterCreate);
        _node.Script.Enqueue(Behaviour.Refuse400);
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);

        var replay = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default));

        replay.Status.Should().NotBe(200);
        replay.Body.GetProperty("code").GetString().Should().NotBe("definite");
        replay.Body.GetProperty("message").GetString().Should().NotContain("nothing was sent");
        Intents("user-1").Single().state.Should().Be(CashOutIntentState.PENDING);

        // The node later answers normally: the replay finds the landed cash-out and the intent adopts it.
        _clock.Advance(TimeSpan.FromMinutes(1));
        var history = Read(await Controller("user-1", On).GetWithdrawals(default));
        history.Body.GetArrayLength().Should().Be(1);
        Intents("user-1").Single().state.Should().Be(CashOutIntentState.SUBMITTED);
        _node.Rows.Should().ContainSingle();
    }

    [PostgresFact]
    public async Task ALaterPositiveAnswerFromTheNode_ReopensARefusedIntent_ButARefusalNeverClosesASettledOne()
    {
        _node.Script.Enqueue(Behaviour.Forbidden403Gate);
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);
        Intents("user-1").Single().state.Should().Be(CashOutIntentState.FAILED);
        lock (_node.Rows) _node.Rows.Add(new FakeNode.Row { Avatar = AvatarOf("user-1").ToString(), Key = "k1", Amount = 500, Status = "Requested" });

        var revealed = Read(await Controller("user-1", On).VoidWithdrawal("k1", default));

        revealed.Body.GetProperty("outcome").GetString().Should().Be("revealed");
        var stored = Intents("user-1").Single();
        (stored.state, stored.nodeIntentId).Should().Be((CashOutIntentState.SUBMITTED, _node.Rows.Single().Id));
    }

    [PostgresFact]
    public async Task AnIntentPastTheWindow_AppearsInTheAdminReviewRead_AndNotBefore()
    {
        _node.Always = Behaviour.TimeoutAfterCreate;
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);
        var before = await ReviewRows();
        _clock.Advance(TimeSpan.FromHours(2));
        await Controller("user-1", On).GetWithdrawals(default);

        var after = await ReviewRows();

        before.GetArrayLength().Should().Be(0);
        after.GetArrayLength().Should().Be(1);
        after[0].GetProperty("userId").GetString().Should().Be("user-1");
        after[0].GetProperty("requestKey").GetString().Should().Be("k1");
    }

    private async Task<JsonElement> ReviewRows()
    {
        await EnsureAdminHostAsync(On);
        var reply = await AdminSendAsync(HttpMethod.Get, ReviewRoute, Admin, AdminRole, adminKey: true, body: null);
        reply.Status.Should().Be(HttpStatusCode.OK);
        return reply.Json;
    }

    [PostgresFact]
    public async Task ABare401_MeansOurOwnCredentialWasRejected_TheIntentStaysOpen_AndTheMemberIsToldNotYetKnown()
    {
        _node.Script.Enqueue(Behaviour.Unauthorized401);

        var reply = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default));

        reply.Status.Should().Be(503, "never a 401 the member could act on");
        reply.Body.GetProperty("code").GetString().Should().Be("unconfirmed");
        reply.Body.GetProperty("message").GetString().Should().Contain("could not confirm whether").And.NotContain("nothing was sent");
        Intents("user-1").Single().state.Should().Be(CashOutIntentState.PENDING);
    }

    [PostgresFact]
    public async Task SwitchOffOrMissing_RefusesEveryWrite_WithNoIntentAndNoNodeCall_ButReadsStillWorkAndNothingIsReplayed()
    {
        foreach (var switches in new[] { MoneySwitches.AllOff, On with { CashOut = false } })
        {
            var reply = Read(await Controller("user-1", switches).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default));
            reply.Status.Should().Be(403);
            reply.Body.GetProperty("code").GetString().Should().Be("payments_not_configured");
        }

        Intents("user-1").Should().BeEmpty();
        _node.Posts.Should().BeEmpty();

        // An intent already sent while the switch was on: reads may learn an outcome, a replayed send may not.
        _node.Script.Enqueue(Behaviour.TimeoutAfterCreate);
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k2", AmountMinorUnits = 500 }, default);
        _clock.Advance(TimeSpan.FromMinutes(5));

        var offRead = Read(await Controller("user-1", On with { CashOut = false }).GetWithdrawals(default));

        offRead.Status.Should().Be(200);
        offRead.Body[0].GetProperty("intentState").GetString().Should().Be("pending");
        _node.Posts.Should().ContainSingle("a switched-off read never re-sends");
        Intents("user-1").Single().state.Should().Be(CashOutIntentState.PENDING);
    }

    [PostgresTheory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ConsentOrEligibilityWithdrawnAfterATimeout_MeansNoReplayIsSent_AndTheIntentStaysUnresolved(bool consentWithdrawn, bool ineligible)
    {
        _node.Always = Behaviour.TimeoutAfterCreate;
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);
        _consentWithdrawn = consentWithdrawn;
        _ineligible = ineligible;
        _clock.Advance(TimeSpan.FromMinutes(5));

        var read = Read(await Controller("user-1", On).GetWithdrawals(default));

        read.Status.Should().Be(200);
        _node.Posts.Should().ContainSingle("a replay can be the first real send, so it needs the original checks");
        var stored = Intents("user-1").Single();
        (stored.state, stored.resolvedAt).Should().Be((CashOutIntentState.PENDING, (DateTime?)null));
        read.Body[0].GetProperty("intentState").GetString().Should().Be("pending");
    }

    [PostgresFact]
    public async Task ABoundedNumberOfReplays_ThenNeedsReview_WithAnOperatorMessageAndNoMoreAutomaticSends()
    {
        _node.Always = Behaviour.TimeoutAfterCreate;
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);

        _clock.Advance(TimeSpan.FromMinutes(20));
        await Controller("user-1", On).GetWithdrawals(default);
        _node.Posts.Should().HaveCount(2, "the backoff has elapsed, so one replay");
        _clock.Advance(TimeSpan.FromMinutes(1));
        await Controller("user-1", On).GetWithdrawals(default);
        _node.Posts.Should().HaveCount(2, "one minute after a check is inside the backoff");

        _clock.Advance(TimeSpan.FromHours(2));
        var review = Read(await Controller("user-1", On).GetWithdrawals(default));
        await Controller("user-1", On).GetWithdrawals(default);

        _node.Posts.Should().HaveCount(2, "past the window nothing is sent automatically");
        var stored = Intents("user-1").Single();
        (stored.state, stored.failureCode).Should().Be((CashOutIntentState.PENDING, CashOutIntentCodes.NeedsReview));
        review.Body[0].GetProperty("status").GetString().Should().Be("NeedsReview");
        review.Body[0].GetProperty("needsReview").GetBoolean().Should().BeTrue();
        review.Body[0].GetProperty("statusMessage").GetString().Should().Be(CashOutIntentStore.NeedsReviewMessage);

        var replayUnderReview = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default));
        replayUnderReview.Body.GetProperty("message").GetString().Should().Be(CashOutIntentStore.NeedsReviewMessage);
        _node.Posts.Should().HaveCount(2, "a replay of a stored review state answers from the record");

        var another = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k2", AmountMinorUnits = 500 }, default));
        another.Status.Should().Be(400, "a cash-out under review still blocks a second one");
        _node.Posts.Should().HaveCount(2);
    }

    [PostgresFact]
    public async Task VoidingAKeyTheNodeNeverSaw_EndsTheIntent_SoANewCashOutCanStart()
    {
        _node.Script.Enqueue(Behaviour.Unavailable503);
        await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k1", AmountMinorUnits = 500 }, default);

        var voided = Read(await Controller("user-1", On).VoidWithdrawal("k1", default));

        voided.Body.GetProperty("outcome").GetString().Should().Be("voided");
        Intents("user-1").Single().state.Should().Be(CashOutIntentState.VOIDED);
        var next = Read(await Controller("user-1", On).Withdraw(new WithdrawRequestDto { RequestKey = "k2", AmountMinorUnits = 500 }, default));
        next.Status.Should().Be(200);
    }

    // -- harness -----------------------------------------------------------------------------------

    private static Guid AvatarOf(string userId) => new(MD5Bytes(userId));

    private static byte[] MD5Bytes(string value) => System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes(value));

    private ArdaNovaDbContext NewContext()
    {
        var context = new ArdaNovaDbContext(_options!);
        lock (_contexts) _contexts.Add(context);
        return context;
    }

    private List<CashOutIntent> Intents(string userId)
    {
        using var db = new ArdaNovaDbContext(_options!);
        return db.CashOutIntents.AsNoTracking().Where(row => row.userId == userId).OrderBy(row => row.createdAt).ToList();
    }

    /// <summary>One request's worth of the real graph: own DbContext, real repositories and unit of work, real cash-out client over the fake node.</summary>
    private PayoutsController Controller(string userId, MoneySwitches switches)
    {
        var context = NewContext();
        var service = NewService(context, out _);
        return new PayoutsController(service, service, switches)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId)], "test")),
                },
            },
        };
    }

    /// <summary>The real service graph over one DbContext: real repositories, unit of work, store and lock; only the node's HTTP is faked.</summary>
    private PayoutService NewService(ArdaNovaDbContext context, out CashOutIntentStore store)
    {
        var unitOfWork = new UnitOfWork(context);
        store = new CashOutIntentStore(
            new Repository<CashOutIntent>(context), unitOfWork, new CashOutIntentLock(context), _clock,
            NullLogger<CashOutIntentStore>.Instance, _policy);
        var eligibility = new Mock<IAzoaValueEligibilityService>();
        eligibility.Setup(v => v.RequireReadyAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string user, string _, CancellationToken _) => _ineligible
                ? ArdaNova.Application.Common.Results.Result<AzoaCustodialAccountStatusDto>.Forbidden("Not eligible.")
                : ArdaNova.Application.Common.Results.Result<AzoaCustodialAccountStatusDto>.Success(new()
                {
                    AvatarId = AvatarOf(user).ToString(), Ready = true, Ownership = "claimed", Consent = "granted",
                    ConsentScopes = _consentWithdrawn ? [] : ["transfer:sign"], ConsentExpiresAt = _clock.GetUtcNow().AddYears(1),
                }));
        return new PayoutService(
            new Repository<PayoutRequest>(context), new Repository<ProjectTokenConfig>(context), unitOfWork,
            new Mock<IMapper>().Object, new Mock<ITokenBalanceService>().Object, new Mock<IExchangeService>().Object,
            eligibility.Object,
            valueKeyGuard: Mock.Of<IPayoutValueKeyGuard>(),
            cashOutNode: new AzoaCashOutClient(new HttpClient(_node) { BaseAddress = new Uri("https://azoa.example") }, NullLogger<AzoaCashOutClient>.Instance),
            userRepository: new Repository<User>(context), timeProvider: _clock, cashOutIntents: store);
    }

    private sealed record Reply(int Status, JsonElement Body);

    private static Reply Read(IActionResult result)
    {
        var response = result.Should().BeAssignableTo<ObjectResult>().Subject;
        return new(response.StatusCode ?? 200, JsonSerializer.SerializeToElement(response.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    public enum Behaviour
    {
        Normal, TimeoutAfterCreate, Unavailable503, Refuse400, Conflict409NoCode, Unrecognised400, NoCode400, Forbidden403, NotFound404,
        Unauthorized401, Forbidden403Gate,
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _now = new(2027, 1, 10, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    /// <summary>
    /// The node's cash-out routes as the AZOA source defines them: one row per (subject, key), a replay returns that row with its
    /// current status and ignores the amount, a refusal after the claim leaves a Refused row, a void either tombstones the key or reveals the row.
    /// </summary>
    private sealed class FakeNode : HttpMessageHandler
    {
        private readonly object _gate = new();
        private readonly HashSet<(string Avatar, string Key)> _voided = [];

        public sealed record Post(string Avatar, string Key, long Amount);

        public sealed class Row
        {
            public string Id { get; init; } = Guid.NewGuid().ToString("N");
            public string Avatar { get; init; } = "";
            public string Key { get; init; } = "";
            public long Amount { get; init; }
            public string Status { get; set; } = "Requested";
        }

        public List<Post> Posts { get; } = [];
        public List<(string Avatar, string Key)> Voids { get; } = [];
        public bool VoidDown { get; set; }
        public bool VoidForbidden { get; set; }

        public bool VoidConsentRequired { get; set; }
        public List<Row> Rows { get; } = [];
        public Queue<Behaviour> Script { get; } = new();
        public Behaviour Always { get; set; } = Behaviour.Normal;
        public Action? OnPost { get; set; }
        public TimeSpan Delay { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var avatar = path.Split('/')[4];
            if (request.Method == HttpMethod.Get && path.EndsWith("/availability", StringComparison.Ordinal))
            {
                return Envelope(HttpStatusCode.OK,
                    """{"available":true,"accountReady":true,"cashableMinorUnits":5000,"onHoldMinorUnits":0,"minimumAmountMinorUnits":100,"maximumAmountMinorUnits":100000,"currencyCode":"USD","statusMessage":"You can take money out."}""");
            }

            if (request.Method == HttpMethod.Get)
            {
                lock (_gate)
                    return Envelope(HttpStatusCode.OK, "[" + string.Join(",", Rows.Where(row => row.Avatar == avatar).Reverse().Select(View)) + "]");
            }

            if (path.EndsWith("/void", StringComparison.Ordinal))
            {
                var voidKey = Uri.UnescapeDataString(path.Split('/')[6]);
                lock (_gate)
                {
                    Voids.Add((avatar, voidKey));
                    if (VoidDown)
                        return Error(HttpStatusCode.ServiceUnavailable, null);
                    if (VoidForbidden)
                        return Error(HttpStatusCode.Forbidden, "FORBIDDEN");
                    if (VoidConsentRequired)
                        return Error(HttpStatusCode.Forbidden, "CONSENT_REQUIRED");
                    var found = Rows.FirstOrDefault(row => row.Avatar == avatar && row.Key == voidKey);
                    if (found is not null)
                        return Envelope(HttpStatusCode.OK, $$"""{"outcome":"revealed","cashOut":{{View(found)}}}""");
                    _voided.Add((avatar, voidKey));
                    return Envelope(HttpStatusCode.OK, """{"outcome":"voided"}""");
                }
            }

            using var document = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var key = document.RootElement.GetProperty("requestKey").GetString()!;
            var amount = document.RootElement.GetProperty("amountMinorUnits").GetInt64();
            Behaviour behaviour;
            lock (_gate)
            {
                Posts.Add(new Post(avatar, key, amount));
                behaviour = Script.Count > 0 ? Script.Dequeue() : Always;
            }

            OnPost?.Invoke();
            if (Delay > TimeSpan.Zero)
                await Task.Delay(Delay, cancellationToken);
            lock (_gate)
            {
                if (_voided.Contains((avatar, key)))
                    return Error(HttpStatusCode.Conflict, "REQUEST_VOIDED");
                switch (behaviour)
                {
                    case Behaviour.Unavailable503:
                        return Error(HttpStatusCode.ServiceUnavailable, null);
                    case Behaviour.Conflict409NoCode:
                        return Error(HttpStatusCode.Conflict, null);
                    case Behaviour.Unrecognised400:
                        return Error(HttpStatusCode.BadRequest, "SOMETHING_NEW");
                    case Behaviour.NoCode400:
                        return Error(HttpStatusCode.BadRequest, null);
                    case Behaviour.Forbidden403:
                        return Error(HttpStatusCode.Forbidden, "SETUP_REQUIRED");
                    case Behaviour.NotFound404:
                        return Error(HttpStatusCode.NotFound, null);
                    case Behaviour.Unauthorized401:
                        return Error(HttpStatusCode.Unauthorized, null);
                    case Behaviour.Forbidden403Gate:
                        return Error(HttpStatusCode.Forbidden, "FORBIDDEN");
                }

                var row = Rows.FirstOrDefault(item => item.Avatar == avatar && item.Key == key);
                if (row is null)
                {
                    row = new Row { Avatar = avatar, Key = key, Amount = amount, Status = behaviour == Behaviour.Refuse400 ? "Refused" : "Requested" };
                    Rows.Add(row);
                }

                if (behaviour == Behaviour.TimeoutAfterCreate)
                    throw new TaskCanceledException("simulated timeout after the node claimed the key");
                return behaviour == Behaviour.Refuse400
                    ? Error(HttpStatusCode.BadRequest, "INVALID_REQUEST")
                    : Envelope(HttpStatusCode.OK, View(row));
            }
        }

        private static string View(Row row)
            => $$"""{"id":"{{row.Id}}","status":"{{row.Status}}","statusMessage":"{{(row.Status == "Paid" ? "Sent to your bank." : "Getting your money ready to send.")}}","amountMinorUnits":{{row.Amount}},"currencyCode":"USD","requestedAt":"2027-01-10T12:00:00Z","paidAt":{{(row.Status == "Paid" ? "\"2027-01-10T12:05:00Z\"" : "null")}},"reversedAt":null}""";

        private static HttpResponseMessage Envelope(HttpStatusCode status, string result)
            => Json(status, $$"""{"isError":false,"result":{{result}}}""");

        private static HttpResponseMessage Error(HttpStatusCode status, string? code)
            => Json(status, $$"""{"isError":true,"message":"node words","code":{{(code is null ? "null" : "\"" + code + "\"")}}}""");

        private static HttpResponseMessage Json(HttpStatusCode status, string body)
            => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}

/// <summary>The production container hands PayoutService its durable store: without it a withdrawal refuses rather than calling the node unrecorded.</summary>
public sealed class CashOutIntentCompositionTests
{
    [Fact]
    public void TheRealContainer_GivesPayoutServiceItsIntentStoreAndLock()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=ardanova_di_test;Username=postgres;Password=not-used",
            [CashOutIntentPolicy.MaximumAttemptsSetting] = "3",
        }).Build();
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns("Staging");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(environment.Object);
        services.AddApplication();
        services.AddInfrastructure(configuration, "Staging");
        services.SuppressManyServiceProvidersCreatedWarning();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        var payouts = scope.ServiceProvider.GetRequiredService<IPayoutService>();

        scope.ServiceProvider.GetRequiredService<ICashOutIntentLock>().Should().BeOfType<CashOutIntentLock>();
        scope.ServiceProvider.GetRequiredService<CashOutIntentStore>().Policy.MaximumAttempts.Should().Be(3, "the send bound is configurable");
        typeof(PayoutService).GetField("_cashOutIntents", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(payouts).Should().BeOfType<CashOutIntentStore>();
    }

    [Theory]
    [InlineData(null, CashOutIntentPolicy.DefaultMaximumAttempts)]
    [InlineData("", CashOutIntentPolicy.DefaultMaximumAttempts)]
    [InlineData("many", CashOutIntentPolicy.DefaultMaximumAttempts)]
    [InlineData("0", CashOutIntentPolicy.DefaultMaximumAttempts)]
    [InlineData("-2", CashOutIntentPolicy.DefaultMaximumAttempts)]
    [InlineData("5", 5)]
    public void TheSendBoundSettingFallsBackToTheDefaultWhenAbsentOrUnusable(string? setting, int expected)
        => CashOutIntentPolicy.FromSetting(setting).MaximumAttempts.Should().Be(expected);
}
