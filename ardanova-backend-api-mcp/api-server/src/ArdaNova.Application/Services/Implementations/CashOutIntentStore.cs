namespace ArdaNova.Application.Services.Implementations;

using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>Serialises one member's cash-out admission inside the open transaction; see Implementations/AGENTS.md §Cash-out intent.</summary>
public interface ICashOutIntentLock
{
    Task AcquireAsync(string userId, CancellationToken ct);
}

/// <summary>Codes stored in <c>CashOutIntent.failureCode</c>; data for operators, never member copy.</summary>
public static class CashOutIntentCodes
{
    public const string NeedsReview = "NEEDS_REVIEW";
    public const string NodeRefused = "NODE_REFUSED";
    public const string NodeReturned = "NODE_RETURNED";
}

/// <summary>Timing for resolving an unanswered cash-out: re-check spacing grows with age; the send count and the age each bound the tries.</summary>
public sealed record CashOutIntentPolicy(
    TimeSpan ResolutionWindow, TimeSpan MinimumRecheck, TimeSpan MaximumRecheck, int MaximumAttempts = CashOutIntentPolicy.DefaultMaximumAttempts)
{
    public const int DefaultMaximumAttempts = 8;
    public const string MaximumAttemptsSetting = "Azoa:CashOut:MaximumAttempts";

    public static readonly CashOutIntentPolicy Default = new(TimeSpan.FromHours(24), TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(30));

    /// <summary>The default policy with the configured send bound; an absent or unusable value keeps the default.</summary>
    public static CashOutIntentPolicy FromSetting(string? maximumAttempts)
        => int.TryParse(maximumAttempts, out var attempts) && attempts >= 1 ? Default with { MaximumAttempts = attempts } : Default;

    /// <summary>Half the intent's age, clamped: geometric backoff between re-checks.</summary>
    public TimeSpan RecheckAfter(TimeSpan age)
        => age / 2 < MinimumRecheck ? MinimumRecheck : age / 2 > MaximumRecheck ? MaximumRecheck : age / 2;
}

/// <summary>One page of the review read; Truncated says more rows were held than the cap returned.</summary>
public sealed record CashOutReviewPage(IReadOnlyList<CashOutIntent> Rows, bool Truncated);

public enum CashOutAdmissionKind { Created, Existing, KeyNamesAnotherAmount, AnotherOpen }

public sealed record CashOutAdmission(CashOutAdmissionKind Kind, CashOutIntent Intent);

/// <summary>Whether a send may go out now; the attempt was counted durably before this was returned.</summary>
public sealed record CashOutSendTicket(CashOutIntent Intent, bool MaySend);

public enum CashOutAnswerKind { Admitted, Refused, Unconfirmed, Voided }

/// <summary>What the node's answer to a cash-out call means for the intent; the only place that decision is made.</summary>
public sealed record CashOutNodeAnswer(CashOutAnswerKind Kind, CashOutRecord? Record = null, string? Code = null, ResultType? Type = null)
{
    /// <summary>
    /// Gate refusals the node raises before any key lookup: the real node sends the plain FORBIDDEN (OffRampService.cs:328-331 KYC,
    /// :336-340 tenant verification; FiatPayoutController.cs:165-176 authorises before RequestAsync); the specific codes are the
    /// ones AzoaNodeClient lifts from a 403's wording (consent, account holder, KYB prefix).
    /// </summary>
    public static readonly IReadOnlySet<string> GateCodes = new HashSet<string>
    {
        "FORBIDDEN",
        UpstreamFailureCodes.ConsentRequired, UpstreamFailureCodes.KybRequired, UpstreamFailureCodes.AccountHolderRequired,
        UpstreamFailureCodes.CounselApprovalRequired,
    };

    /// <summary>Definite only on a 400/422 with INVALID_REQUEST or REQUEST_DECLINED, or a 409 REQUEST_VOIDED; anything else is not known.</summary>
    public static CashOutNodeAnswer From(Result<CashOutRecord> result)
    {
        if (result.IsSuccess && result.Value is { } record)
            return new(CashOutAnswerKind.Admitted, record);

        var code = string.IsNullOrWhiteSpace(result.Code) ? null : result.Code.Trim().ToUpperInvariant();
        var definite = code is not null && (
            (result.Type is ResultType.BadRequest or ResultType.ValidationError
                && code is UpstreamFailureCodes.InvalidRequest or UpstreamFailureCodes.RequestDeclined)
            || (result.Type is ResultType.Conflict && code == UpstreamFailureCodes.RequestVoided)
            || (result.Type is ResultType.Forbidden && GateCodes.Contains(code)));
        return new(definite ? CashOutAnswerKind.Refused : CashOutAnswerKind.Unconfirmed, null, code, result.Type);
    }
}

/// <summary>
/// ArdaNova's durable record that a member asked for a cash-out (durable-before-call). Admission is one
/// transaction under a per-member lock; outcomes are recorded under the same lock, only onto an open row.
/// </summary>
public sealed class CashOutIntentStore(
    IRepository<CashOutIntent> intents,
    IUnitOfWork unitOfWork,
    ICashOutIntentLock memberLock,
    TimeProvider clock,
    ILogger<CashOutIntentStore> logger,
    CashOutIntentPolicy? policy = null)
{
    public const string Currency = "USD";

    /// <summary>Raw-SQL partial unique index (prisma/migrations/README.md): one non-terminal intent per member.</summary>
    public const string OpenIntentIndexName = "CashOutIntent_userId_open_key";

    /// <summary>True when the failure is a unique violation (23505) on the open-intent index; belt and braces behind the member lock.</summary>
    public static bool IsOpenIntentConflict(DbUpdateException failure)
        => failure.InnerException is DbException { SqlState: "23505" } inner
            && string.Equals(ConstraintNameOf(inner), OpenIntentIndexName, StringComparison.Ordinal);

    // Provider-reported constraint/index name read by property so the Application layer needs no Npgsql reference (Npgsql's PostgresException.ConstraintName).
    private static string? ConstraintNameOf(DbException failure)
        => failure.GetType().GetProperty("ConstraintName")?.GetValue(failure) as string;

    public CashOutIntentPolicy Policy { get; } = policy ?? CashOutIntentPolicy.Default;

    public static bool IsOpen(CashOutIntent intent)
        => intent.state is CashOutIntentState.PENDING or CashOutIntentState.SUBMITTED;

    /// <summary>A FAILED intent the node later proved live while the member already had another open: held for review, outside the open-intent index.</summary>
    public static bool IsReopenConflict(CashOutIntent intent)
        => intent.state == CashOutIntentState.FAILED && intent.failureCode == CashOutIntentCodes.NeedsReview;

    public static bool NeedsReview(CashOutIntent intent)
        => (IsOpen(intent) || IsReopenConflict(intent)) && intent.failureCode == CashOutIntentCodes.NeedsReview;

    /// <summary>Unresolved intents block a new cash-out and are the ones an operator can resolve.</summary>
    public static bool IsUnresolved(CashOutIntent intent) => IsOpen(intent) || IsReopenConflict(intent);

    private static Expression<Func<CashOutIntent, bool>> UnresolvedFor(string userId)
        => row => row.userId == userId
            && (row.state == CashOutIntentState.PENDING || row.state == CashOutIntentState.SUBMITTED
                || (row.state == CashOutIntentState.FAILED && row.failureCode == CashOutIntentCodes.NeedsReview));

    /// <summary>Writes the intent (state PENDING) before any node call, or returns what already stands in its way.</summary>
    public async Task<CashOutAdmission> AdmitAsync(
        string userId, Guid avatarId, string requestKey, long amountMinorUnits, CancellationToken ct)
        => await AdmitOnceAsync(userId, avatarId, requestKey, amountMinorUnits, retryIfRivalGone: true, ct)
            ?? throw new InvalidOperationException("Cash-out admission retry returned no result.");

    // Null only when the competing open row vanished before the re-read: the caller admits once more under the lock.
    private async Task<CashOutAdmission?> AdmitOnceAsync(
        string userId, Guid avatarId, string requestKey, long amountMinorUnits, bool retryIfRivalGone, CancellationToken ct)
    {
        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            await memberLock.AcquireAsync(userId, ct);

            var existing = await intents.FindOneAsync(row => row.userId == userId && row.requestKey == requestKey, ct);
            if (existing is not null)
            {
                await unitOfWork.CommitTransactionAsync(ct);
                return new(existing.amountMinorUnits == amountMinorUnits
                    ? CashOutAdmissionKind.Existing : CashOutAdmissionKind.KeyNamesAnotherAmount, existing);
            }

            // Deny by default: one unresolved cash-out per member, whatever key a new request carries.
            var open = await intents.FindOneAsync(UnresolvedFor(userId), ct);
            if (open is not null)
            {
                await unitOfWork.CommitTransactionAsync(ct);
                return new(CashOutAdmissionKind.AnotherOpen, open);
            }

            var now = clock.GetUtcNow().UtcDateTime;
            var intent = new CashOutIntent
            {
                id = Guid.NewGuid().ToString("N"),
                userId = userId,
                avatarId = avatarId.ToString("D"),
                requestKey = requestKey,
                amountMinorUnits = amountMinorUnits,
                currencyCode = Currency,
                state = CashOutIntentState.PENDING,
                createdAt = now,
                updatedAt = now,
            };
            await intents.AddAsync(intent, ct);
            await unitOfWork.SaveChangesAsync(ct);
            await unitOfWork.CommitTransactionAsync(ct);
            return new(CashOutAdmissionKind.Created, intent);
        }
        catch (DbUpdateException failure) when (IsOpenIntentConflict(failure))
        {
            // The lock should make this unreachable; if a competing open row still won, answer "already in progress", not a 500.
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            unitOfWork.ClearTrackedChanges();
            var open = await intents.FindOneAsync(UnresolvedFor(userId), ct);
            if (open is null)
            {
                if (retryIfRivalGone)
                    return await AdmitOnceAsync(userId, avatarId, requestKey, amountMinorUnits, retryIfRivalGone: false, ct);
                throw;
            }

            logger.LogWarning("Cash-out admission for user {UserId} hit the open-intent index; answered as already in progress.", userId);
            return new(CashOutAdmissionKind.AnotherOpen, open);
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            unitOfWork.ClearTrackedChanges();
            throw;
        }
    }

    /// <summary>Applies a node answer to the intent under the member lock; a row that already left its open states is returned untouched.</summary>
    public async Task<CashOutIntent> RecordAsync(string intentId, CashOutNodeAnswer answer, CancellationToken ct, bool firstSend = false)
    {
        unitOfWork.ClearTrackedChanges();
        var owner = await intents.FindOneAsync(row => row.id == intentId, ct)
            ?? throw new InvalidOperationException("A cash-out intent vanished after it was written.");
        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            await memberLock.AcquireAsync(owner.userId, ct);
            unitOfWork.ClearTrackedChanges();
            var row = await intents.FindOneAsync(item => item.id == intentId, ct);
            // The node is the authority: a positive answer reopens a refused intent; no refusal ever closes a settled one.
            var reopening = row is not null && row.state == CashOutIntentState.FAILED && answer.Kind == CashOutAnswerKind.Admitted;
            if (row is not null && (IsOpen(row) || reopening))
            {
                // A reopen beside another open intent is recorded but kept out of the open states (one open intent per member).
                var reopenBlocked = reopening && await intents.FindOneAsync(
                    item => item.userId == row.userId && item.id != row.id
                        && (item.state == CashOutIntentState.PENDING || item.state == CashOutIntentState.SUBMITTED), ct) is not null;
                // A refusal proves "nothing sent" only for the first send of an intent no earlier call could have touched: the node
                // refuses amount limits, account readiness, quotes and every gate BEFORE it looks the key up (AZOA OffRampService.cs:306-347,
                // claim at :382), so on a replay such an answer would hide an original that landed. Only REQUEST_VOIDED describes the stored
                // key. lastCheckedAt is null until some answer was recorded.
                var describesStoredKey = answer.Code == UpstreamFailureCodes.RequestVoided;
                var preLookupRefusal = answer.Kind == CashOutAnswerKind.Refused && !describesStoredKey
                    && !(firstSend && row.lastCheckedAt is null);
                Apply(row, preLookupRefusal ? answer with { Kind = CashOutAnswerKind.Unconfirmed } : answer, clock.GetUtcNow().UtcDateTime, reopenBlocked);
                await unitOfWork.SaveChangesAsync(ct);
            }

            await unitOfWork.CommitTransactionAsync(ct);
            return row!;
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            unitOfWork.ClearTrackedChanges();
            throw;
        }
    }

    /// <summary>A node void that proved nothing can be sent under the key ends the intent; a reveal adopts the node's cash-out.</summary>
    public async Task<CashOutIntent?> RecordVoidAsync(string userId, string requestKey, CashOutRecord? revealed, CancellationToken ct)
    {
        var intent = await ReadByKeyAsync(userId, requestKey, ct);
        if (intent is null)
            return null;

        return await RecordAsync(
            intent.id, revealed is null ? new(CashOutAnswerKind.Voided) : new(CashOutAnswerKind.Admitted, revealed), ct);
    }

    /// <summary>Counts the attempt durably BEFORE a send; at the bound an unanswered intent goes to review instead of sending.</summary>
    public async Task<CashOutSendTicket> BeginSendAsync(string intentId, CancellationToken ct)
    {
        unitOfWork.ClearTrackedChanges();
        var owner = await intents.FindOneAsync(row => row.id == intentId, ct)
            ?? throw new InvalidOperationException("A cash-out intent vanished after it was written.");
        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            await memberLock.AcquireAsync(owner.userId, ct);
            unitOfWork.ClearTrackedChanges();
            var row = await intents.FindOneAsync(item => item.id == intentId, ct);
            var maySend = row is not null && IsOpen(row) && !NeedsReview(row);
            if (maySend)
            {
                row!.updatedAt = clock.GetUtcNow().UtcDateTime;
                if (row.state == CashOutIntentState.PENDING && row.failureCode is null && row.attemptCount >= Policy.MaximumAttempts)
                {
                    row.failureCode = CashOutIntentCodes.NeedsReview;
                    maySend = false;
                    logger.LogError(
                        "Cash-out intent {IntentId} for user {UserId} is unresolved after {Attempts} sends; operator review needed.",
                        row.id, row.userId, row.attemptCount);
                }
                else
                {
                    row.attemptCount++;
                }

                await unitOfWork.SaveChangesAsync(ct);
            }

            await unitOfWork.CommitTransactionAsync(ct);
            return new(row!, maySend);
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            unitOfWork.ClearTrackedChanges();
            throw;
        }
    }

    /// <summary>The member's unresolved cash-out: open, or held for review after a conflicting reopen.</summary>
    public Task<CashOutIntent?> ReadOpenAsync(string userId, CancellationToken ct)
        => intents.FindOneAsync(UnresolvedFor(userId), ct);

    public Task<CashOutIntent?> ReadByIdAsync(string intentId, CancellationToken ct)
        => intents.FindOneAsync(row => row.id == intentId, ct);

    public Task<CashOutIntent?> ReadByKeyAsync(string userId, string requestKey, CancellationToken ct)
        => intents.FindOneAsync(row => row.userId == userId && row.requestKey == requestKey, ct);

    public async Task<IReadOnlyList<CashOutIntent>> ListAsync(string userId, int limit, CancellationToken ct)
        => (await intents.FindAsync(row => row.userId == userId, ct))
            .OrderByDescending(row => row.createdAt).Take(limit).ToList();

    public const int ReviewReadLimit = 200;

    /// <summary>Intents held for review (open ones past a bound, and reopens beside another open intent), oldest first, capped.</summary>
    public async Task<CashOutReviewPage> ListNeedingReviewAsync(CancellationToken ct, int limit = ReviewReadLimit)
    {
        // Oldest first and oldest kept: the longest-waiting intents need an operator most; id breaks createdAt ties; one extra row detects truncation.
        var rows = await intents.Query().Where(row => row.failureCode == CashOutIntentCodes.NeedsReview
                && (row.state == CashOutIntentState.PENDING || row.state == CashOutIntentState.SUBMITTED || row.state == CashOutIntentState.FAILED))
            .OrderBy(row => row.createdAt).ThenBy(row => row.id).Take(limit + 1).ToListAsync(ct);
        return new(rows.Take(limit).ToList(), rows.Count > limit);
    }

    public TimeSpan AgeOf(CashOutIntent intent) => clock.GetUtcNow().UtcDateTime - intent.createdAt;

    /// <summary>True once the spacing for this intent's age has passed since it was last checked.</summary>
    public bool IsDueForRecheck(CashOutIntent intent)
        => !NeedsReview(intent)
            && clock.GetUtcNow().UtcDateTime - (intent.lastCheckedAt ?? intent.createdAt) >= Policy.RecheckAfter(AgeOf(intent));

    public bool IsPastWindow(CashOutIntent intent) => AgeOf(intent) >= Policy.ResolutionWindow;

    /// <summary>Stops automatic resolution of an unanswered intent without touching what it may have sent.</summary>
    public async Task<CashOutIntent> MarkNeedsReviewAsync(string intentId, CancellationToken ct)
        => await RecordAsync(intentId, new(CashOutAnswerKind.Unconfirmed), ct);

    private void Apply(CashOutIntent row, CashOutNodeAnswer answer, DateTime now, bool reopenBlocked = false)
    {
        var wasReopenConflict = IsReopenConflict(row);
        row.lastCheckedAt = now;
        row.updatedAt = now;
        switch (answer.Kind)
        {
            case CashOutAnswerKind.Admitted:
                var node = answer.Record!;
                row.nodeIntentId ??= node.Id;
                row.nodeStatus = node.Status;
                row.currencyCode = node.CurrencyCode;
                row.failureCode = null;
                switch (node.Status.Trim().ToLowerInvariant())
                {
                    case "paid":
                        row.state = CashOutIntentState.PAID;
                        row.resolvedAt = now;
                        row.paidAt = node.PaidAt?.UtcDateTime ?? now;
                        break;
                    case "reversed":
                        row.state = CashOutIntentState.REVERSED;
                        row.reversedAt = node.ReversedAt?.UtcDateTime ?? now;
                        row.resolvedAt = now;
                        break;
                    case "refused":
                        Fail(row, CashOutIntentCodes.NodeRefused, now);
                        break;
                    case "returned":
                        Fail(row, CashOutIntentCodes.NodeReturned, now);
                        break;
                    default:
                        if (reopenBlocked)
                        {
                            // Truth kept (node id and status); state stays terminal for the open-intent index and NEEDS_REVIEW surfaces it.
                            row.state = CashOutIntentState.FAILED;
                            row.failureCode = CashOutIntentCodes.NeedsReview;
                            if (!wasReopenConflict)
                            {
                                logger.LogError(
                                    "Cash-out intent {IntentId} for user {UserId} is live at the node ({NodeStatus}) but the member has another open intent; held for operator review.",
                                    row.id, row.userId, node.Status);
                            }

                            break;
                        }

                        row.state = CashOutIntentState.SUBMITTED;
                        row.resolvedAt = null;
                        break;
                }

                break;
            case CashOutAnswerKind.Refused:
                Fail(row, answer.Code, now);
                break;
            case CashOutAnswerKind.Voided:
                row.state = CashOutIntentState.VOIDED;
                row.failureCode = UpstreamFailureCodes.RequestVoided;
                row.resolvedAt = now;
                break;
            default:
                if (answer.Type is ResultType.Unauthorized or ResultType.Forbidden)
                {
                    // An unrecognised 401/403 (the client folds a rejected credential into Forbidden) goes to operators; the member is only told "not yet known".
                    logger.LogError("AZOA refused cash-out intent {IntentId} (user {UserId}) with an unrecognised 401/403; the intent stays open for review.", row.id, row.userId);
                }

                // Not known: stays open. Only a request the node never answered ages into review.
                if (row.state == CashOutIntentState.PENDING
                    && row.failureCode is null
                    && now - row.createdAt >= Policy.ResolutionWindow)
                {
                    row.failureCode = CashOutIntentCodes.NeedsReview;
                    logger.LogError(
                        "Cash-out intent {IntentId} for user {UserId} is unresolved after {Window}; operator review needed.",
                        row.id, row.userId, Policy.ResolutionWindow);
                }

                break;
        }
    }

    private static void Fail(CashOutIntent row, string? code, DateTime now)
    {
        row.state = CashOutIntentState.FAILED;
        row.failureCode = code;
        row.resolvedAt = now;
    }

    // -- what the member reads --------------------------------------------------------------------

    public const string PendingMessage = "We are confirming this cash-out. Nothing more is needed from you.";
    public const string NeedsReviewMessage = "We could not confirm whether this cash-out was sent. Support has been notified and must resolve it; please do not start another.";
    public const string ConflictReviewMessage = "Our payment partner accepted this cash-out after you had started another. Support is checking both; please do not start another.";
    public const string RefusedMessage = "This cash-out did not go through, so nothing was sent.";
    public const string ReturnedMessage = "This cash-out did not go through and your balance was restored.";
    public const string VoidedMessage = "This request was cancelled, so nothing was sent.";
    public const string SubmittedMessage = "Your cash-out was accepted and is on its way.";
    public const string GateRefusedMessage = "Your account setup or permission is incomplete, so nothing was sent. Finish the verification step on your payouts page, then try again.";
    public const string GateOpenMessage = "Your account setup or permission is incomplete right now. Your request stays saved; finish the verification step on your payouts page and check again before starting another.";
    public const string PaidMessage = "Sent to your bank.";
    public const string ReversedMessage = "Your bank sent this payment back. Support is looking into it.";
    public const string InFlightMessage = "You already have a cash-out in progress. Wait for it to finish before starting another.";

    /// <summary>What the member reads for an intent held for review: a reopen beside another open intent is not "unconfirmed".</summary>
    public static string ReviewMessage(CashOutIntent intent) => IsReopenConflict(intent) ? ConflictReviewMessage : NeedsReviewMessage;

    /// <summary>The member's view of one intent: the node's own record when it has one, else ArdaNova's plain words for the state.</summary>
    public static CashOutRecord ViewOf(CashOutIntent intent, CashOutRecord? node)
    {
        var state = intent.state.ToString().ToLowerInvariant();
        var review = NeedsReview(intent);
        if (node is not null)
        {
            var seen = node with { IntentId = intent.id, RequestKey = intent.requestKey, IntentState = state, NeedsReview = review };
            return review ? seen with { Status = "NeedsReview", StatusMessage = ReviewMessage(intent) } : seen;
        }

        var (status, message) = intent.state switch
        {
            _ when review => ("NeedsReview", ReviewMessage(intent)),
            CashOutIntentState.PENDING => ("Pending", PendingMessage),
            CashOutIntentState.SUBMITTED => (intent.nodeStatus ?? "Requested", SubmittedMessage),
            CashOutIntentState.PAID => ("Paid", PaidMessage),
            CashOutIntentState.REVERSED => ("Reversed", ReversedMessage),
            CashOutIntentState.VOIDED => ("Voided", VoidedMessage),
            _ when intent.failureCode == CashOutIntentCodes.NodeReturned => ("Returned", ReturnedMessage),
            _ when intent.failureCode is not null && CashOutNodeAnswer.GateCodes.Contains(intent.failureCode) => ("Refused", GateRefusedMessage),
            _ => ("Refused", RefusedMessage),
        };
        return new CashOutRecord(
            intent.id, status, message, intent.amountMinorUnits, intent.currencyCode,
            new DateTimeOffset(DateTime.SpecifyKind(intent.createdAt, DateTimeKind.Utc)),
            intent.paidAt is { } paid ? new DateTimeOffset(DateTime.SpecifyKind(paid, DateTimeKind.Utc)) : null,
            intent.reversedAt is { } reversed ? new DateTimeOffset(DateTime.SpecifyKind(reversed, DateTimeKind.Utc)) : null,
            intent.id, intent.requestKey, state, review);
    }
}
