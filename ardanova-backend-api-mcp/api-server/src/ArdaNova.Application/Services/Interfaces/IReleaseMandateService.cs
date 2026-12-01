namespace ArdaNova.Application.Services.Interfaces;

using ArdaNova.Domain.Models.Enums;
using Microsoft.Extensions.Configuration;

/// <summary>Releases matured worker windows by asking AZOA for a release mandate (contract A16, ledger P4-04).</summary>
public interface IReleaseMandateService
{
    /// <summary>What the running configuration will do; agrees with what <see cref="SweepAsync"/> enforces.</summary>
    ReleaseMandateCapability Capability { get; }

    /// <summary>One bounded pass over worker windows: claim, record intent, call AZOA, record its answer. Off = no reads, no calls.</summary>
    Task<ReleaseMandateSweep> SweepAsync(DateTimeOffset now, CancellationToken ct = default);

    /// <summary>
    /// Operator re-arm: moves a NeedsReview window back to Held so the next sweep looks again; the admin route is the caller.
    /// Acknowledged revoked/cancelled mandate ids are recorded with who acknowledged them; only then may the window offer again.
    /// <paramref name="windowHoldId"/>, when given, must be the allocation's current window.
    /// </summary>
    Task<ReleaseMandateRearm> RearmAsync(string allocationId, IReadOnlyCollection<string>? acknowledgedMandateIds = null,
        string? acknowledgedByUserId = null, string? reason = null, string? windowHoldId = null, CancellationToken ct = default);

    /// <summary>Windows an operator must look at: in review, or past the attempt ceiling and only reading the node. Reads work with the switch off.</summary>
    Task<ReleaseMandateReview> ListReviewAsync(CancellationToken ct = default);
}

/// <summary>The review read: the switch as the worker sees it, and the rows needing attention.</summary>
public sealed record ReleaseMandateReview(bool SwitchEnabled, IReadOnlyList<ReleaseMandateReviewRow> Rows, bool Truncated = false);

/// <summary>
/// One window needing attention; <see cref="Message"/> is the operator text the sweep recorded.
/// <see cref="RearmsLast24Hours"/> counts accepted re-arms in the 24 hours before the read; <see cref="LastRearm"/> is the latest accepted one.
/// </summary>
public sealed record ReleaseMandateReviewRow(
    string AllocationId, string HoldId, string AttemptState, string? MirrorState, int AttemptCount, string? Code, string? Message,
    string? MandateId, DateTimeOffset? NextAttemptAt, DateTimeOffset UpdatedAt, bool ReadOnlyReconcile,
    int RearmsLast24Hours = 0, ReleaseMandateLastRearm? LastRearm = null);

/// <summary>Who last re-armed a window, when, and why.</summary>
public sealed record ReleaseMandateLastRearm(string? ActorUserId, DateTimeOffset At, string? Reason);

/// <summary>Re-arm answer: done (with the state the window is now in), or refused with the reason.</summary>
public sealed record ReleaseMandateRearm(bool Rearmed, string? Refusal, string? MirrorState = null, string? AttemptState = null)
{
    public const string WindowMismatch = "The window named is not the allocation's current window.";
    public const string ReasonRequired = "A re-arm needs a reason, recorded with the acknowledgement.";
    public const string MandateIdsRequired = "A re-arm needs the revoked or cancelled mandate ids it acknowledges; it never resets a window by default.";
    public const string AcknowledgedElsewhere = "A mandate id is already acknowledged under another allocation.";
    public const string AcknowledgerRequired = "Acknowledging a revoked or cancelled mandate needs the user who acknowledged it.";
    public const string SwitchedOff = "Release mandates are switched off.";
    public const string NotInReview = "The window is not in review.";
    public const string RearmLimitReached = "This window has already been re-armed the maximum number of times in the last 24 hours.";
    public const string InputOutOfBounds = "A re-arm takes 1-10 distinct mandate ids of at most 200 characters and a reason of at most 500 characters.";

    public const int MaximumMandateIds = 10;
    public const int MaximumMandateIdLength = 200;
    public const int MaximumReasonLength = 500;

    /// <summary>The request-shape error, or null when the ids and reason are within bounds. An empty id list is the service's MandateIdsRequired.</summary>
    public static string? InputError(IReadOnlyCollection<string>? mandateIds, string? reason)
    {
        if (reason is { } text && text.Trim().Length > MaximumReasonLength)
            return InputOutOfBounds;
        if (mandateIds is null)
            return null;
        if (mandateIds.Count > MaximumMandateIds
            || mandateIds.Any(id => string.IsNullOrWhiteSpace(id) || id.Trim().Length > MaximumMandateIdLength)
            || mandateIds.Select(id => id.Trim()).Distinct(StringComparer.Ordinal).Count() != mandateIds.Count)
            return InputOutOfBounds;
        return null;
    }

    /// <summary>The stable code stored in <c>ReleaseMandateRearmEvent.refusalCode</c>; never the prose.</summary>
    public static string CodeFor(string? refusal) => refusal switch
    {
        WindowMismatch => "WINDOW_MISMATCH",
        ReasonRequired => "REASON_REQUIRED",
        MandateIdsRequired => "MANDATE_IDS_REQUIRED",
        AcknowledgedElsewhere => "ACKNOWLEDGED_ELSEWHERE",
        AcknowledgerRequired => "ACKNOWLEDGER_REQUIRED",
        SwitchedOff => "SWITCHED_OFF",
        NotInReview => "NOT_IN_REVIEW",
        RearmLimitReached => "REARM_LIMIT_REACHED",
        InputOutOfBounds => "INPUT_OUT_OF_BOUNDS",
        _ => "REFUSED",
    };
}

/// <summary>The release-mandate switch, read once at boot. Anything but a literal true is off.</summary>
public sealed record ReleaseMandateSwitch(bool Enabled)
{
    public const string Key = "Azoa:EnableReleaseMandates";

    /// <summary>The fail-closed value.</summary>
    public static readonly ReleaseMandateSwitch Off = new(false);

    public static ReleaseMandateSwitch FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new(bool.TryParse(configuration[Key], out var on) && on);
    }
}

/// <summary>Capabilities entry: switched on, and whether a node transport is bound behind it.</summary>
public sealed record ReleaseMandateCapability(bool Enabled, bool TransportBound, string? UnavailableReason)
{
    public bool Available => Enabled && TransportBound;
}

/// <summary>Counts from one sweep, for logs and tests.</summary>
public sealed record ReleaseMandateSweep(int Claimed, int Activated, int Released, int NeedsReview, int Ambiguous, int NotReady)
{
    public static readonly ReleaseMandateSweep Nothing = new(0, 0, 0, 0, 0, 0);
}

/// <summary>Local mirror states written to <c>TokenAllocation.workerHoldState</c> by the mandate flow.</summary>
public static class ReleaseMandateStates
{
    /// <summary>Claimed durably before any call; an ambiguous outcome leaves the row here.</summary>
    public const string Pending = "ReleaseMandatePending";

    /// <summary>AZOA accepted the mandate; its worker releases at the window. Not yet released.</summary>
    public const string Active = "ReleaseMandateActive";

    /// <summary>AZOA reported a terminal mandate (Revoked, Cancelled) or a refusal retrying cannot fix. Waits for an operator re-arm.</summary>
    public const string NeedsReview = "ReleaseMandateNeedsReview";

    /// <summary>AZOA's receipt says the window was released to the worker's wallet.</summary>
    public const string Released = "Released";
}

/// <summary>Per-sweep ceilings on retries, outbound node calls and how long a started release may run.</summary>
public sealed record ReleaseMandateLimits(int MaximumAttempts, int MaximumNodeCallsPerSweep, int OperationInFlightHours, TimeSpan? LeaseOverride = null,
    int MaximumRearmsPer24Hours = 3)
{
    public const string Section = "Azoa:ReleaseMandates";

    /// <summary>Conservative defaults: 20 attempts per window, 60 node calls per sweep, 24 hours for a started release, 3 accepted re-arms per window per 24 hours.</summary>
    public static readonly ReleaseMandateLimits Default = new(20, 60, 24);

    public static ReleaseMandateLimits FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        int Read(string key, int fallback) => int.TryParse(configuration[$"{Section}:{key}"], out var value) && value > 0 ? value : fallback;
        return new(Read("MaximumAttempts", Default.MaximumAttempts), Read("MaximumNodeCallsPerSweep", Default.MaximumNodeCallsPerSweep),
            Read("OperationInFlightHours", Default.OperationInFlightHours), null, Read("MaximumRearmsPer24Hours", Default.MaximumRearmsPer24Hours));
    }
}

/// <summary>Counts outbound node calls in one sweep; the sweep starts no new row once the ceiling is reached.</summary>
public sealed class ReleaseMandateCallBudget(int ceiling)
{
    private int _spent;
    public int Spent => Volatile.Read(ref _spent);
    public bool Exhausted => Spent >= ceiling;
    public void Spend() => Interlocked.Increment(ref _spent);
}

/// <summary>The attempt's lease ran out and another worker took over; this worker must send and record nothing more.</summary>
public sealed class ReleaseMandateLeaseLostException(string attemptId)
    : Exception($"The lease on release mandate attempt {attemptId} is no longer held; nothing was sent.");

/// <summary>The request the node call will carry, persisted BEFORE the call so a retry resends the same request id.</summary>
public sealed record ReleaseMandateIntent(string RequestKey, DateTimeOffset ExpiresAt, string PayloadHash);

/// <summary>The durable attempt row as a claim saw it.</summary>
public sealed record ReleaseMandateAttemptSnapshot(
    string Id, string RequestKey, int AttemptCount, DateTimeOffset? ExpiresAt, string? PayloadHash, string? FailureCode, string? MandateId,
    DateTime LeaseToken);

/// <summary>One worker window a claim handed to the node port. Built only from the locked row.</summary>
public sealed record ReleaseMandateOrder(
    string AllocationId,
    string ChainType,
    string WorkerHoldId,
    DateTimeOffset NotBefore,
    string? RecipientAvatarId,
    string? RecipientWalletId,
    string? RecipientWalletAddress,
    System.Numerics.BigInteger ExpectedQuantityBaseUnits,
    DateTimeOffset? ActiveSince,
    ReleaseMandateAttemptSnapshot Attempt,
    IReadOnlySet<string> AcknowledgedMandateIds);

/// <summary>What the node said, sorted by what the local mirror may do with it.</summary>
public enum ReleaseMandateOutcomeKind
{
    /// <summary>Mandate accepted and Active; release still to come.</summary>
    Active,

    /// <summary>AZOA's receipt: mandate completed with an operation id.</summary>
    Released,

    /// <summary>Terminal on AZOA, or a refusal retrying cannot fix. Operator re-arms.</summary>
    NeedsReview,

    /// <summary>Unknown whether AZOA acted (timeout, 5xx, unrecognised or missing code). Retry the same request after backoff.</summary>
    Ambiguous,

    /// <summary>Definite: no mandate exists from this attempt (a recognised refusal, or refused before any call). Retry after backoff.</summary>
    NotReady,
}

/// <summary>The node port's answer for one window; <see cref="Code"/> is AZOA's machine code when it sent a recognised one.</summary>
public sealed record ReleaseMandateOutcome(ReleaseMandateOutcomeKind Kind, string? MandateId, string? OperationId, string? Reason, string? Code = null)
{
    public static ReleaseMandateOutcome NotReady(string reason, string? code = null) => new(ReleaseMandateOutcomeKind.NotReady, null, null, reason, code);
    public static ReleaseMandateOutcome Ambiguous(string? mandateId, string reason, string? code = null) => new(ReleaseMandateOutcomeKind.Ambiguous, mandateId, null, reason, code);
    public static ReleaseMandateOutcome NeedsReview(string? mandateId, string reason, string? code = null) => new(ReleaseMandateOutcomeKind.NeedsReview, mandateId, null, reason, code);
}

/// <summary>AZOA's <c>api/hold-release-mandates</c> door.</summary>
public interface IReleaseMandateNode
{
    /// <summary>
    /// Adopts an existing mandate for the window, else offers and accepts one. <paramref name="recordIntent"/> must
    /// commit the request before the offer is sent.
    /// </summary>
    Task<ReleaseMandateOutcome> EnsureMandateAsync(ReleaseMandateOrder order, DateTimeOffset now,
        Func<ReleaseMandateIntent, CancellationToken, Task> recordIntent, ReleaseMandateCallBudget budget, CancellationToken ct = default);

    /// <summary>
    /// Read-only: lists the window's mandates and adopts one found live or completed. Sends nothing. Used once the attempt
    /// ceiling is reached with a request already recorded, because the node may hold that mandate.
    /// </summary>
    Task<ReleaseMandateOutcome> ReconcileAsync(ReleaseMandateOrder order, DateTimeOffset now, ReleaseMandateCallBudget budget,
        CancellationToken ct = default);

    /// <summary>Reads the window's mandate for AZOA's receipt.</summary>
    Task<ReleaseMandateOutcome> ReadAsync(ReleaseMandateOrder order, DateTimeOffset now,
        Func<ReleaseMandateIntent, CancellationToken, Task> recordIntent, ReleaseMandateCallBudget budget, CancellationToken ct = default);
}

/// <summary>What one attempt ended as, written with the mirror transition in one transaction.</summary>
public sealed record ReleaseMandateAttemptResult(
    ReleaseMandateAttemptState State, string? MandateId, string? OperationId, string? FailureCode, string? Message, DateTimeOffset? NextAttemptAt);

/// <summary>Row-locked claims and transitions over worker windows and their attempt rows.</summary>
public interface IReleaseMandateStore
{
    /// <summary>
    /// Releasable rows only (matured, gate-liquid, attempt neither released nor in review, lease and backoff elapsed),
    /// ordered by (window, id) and paged by keyset after <paramref name="after"/>.
    /// </summary>
    Task<IReadOnlyList<ReleaseMandateCandidate>> ListCandidatesAsync(DateTimeOffset now,
        ReleaseMandateCandidate? after, int limit, CancellationToken ct = default);

    /// <summary>Locks the row, re-checks maturity and state, and writes the attempt intent (PENDING, lease). Null when not claimable.</summary>
    Task<ReleaseMandateClaim?> TryClaimAsync(string allocationId, DateTimeOffset now, TimeSpan lease, CancellationToken ct = default);

    /// <summary>
    /// Commits the exact request an attempt is about to send. Always precedes the offer call. Fenced: throws
    /// <see cref="ReleaseMandateLeaseLostException"/> unless the caller still holds the lease it claimed, judged on the database clock.
    /// </summary>
    Task RecordIntentAsync(string attemptId, DateTime leaseToken, ReleaseMandateIntent intent, CancellationToken ct = default);

    /// <summary>
    /// Locks the row and moves the mirror from <paramref name="expectedState"/> only, writing the result to that one attempt.
    /// False when the lease was lost or the row moved on; nothing is written then.
    /// </summary>
    Task<bool> CompleteAsync(string allocationId, string attemptId, DateTime leaseToken, string expectedState, string? nextState,
        DateTimeOffset now, bool synced, ReleaseMandateAttemptResult result, CancellationToken ct = default);

    /// <summary>
    /// Operator re-arm under the row lock: records acknowledgements, resets the current window's attempt, returns the mirror to Held.
    /// Writes one <c>ReleaseMandateRearmEvent</c> whatever the outcome: in the same transaction as the reset when accepted, alone when refused.
    /// Refuses once <paramref name="maximumRearmsPer24Hours"/> accepted re-arms exist for the window in the 24 hours before <paramref name="now"/>.
    /// </summary>
    Task<ReleaseMandateRearm> RearmAsync(string allocationId, IReadOnlyCollection<string> acknowledgedMandateIds,
        string? acknowledgedByUserId, string? reason, DateTimeOffset now, int maximumRearmsPer24Hours, string? windowHoldId = null, CancellationToken ct = default);

    /// <summary>Records a re-arm the service refused before the store (switch off, bad input): one refused event, nothing else changes.</summary>
    Task RecordRearmRefusalAsync(string allocationId, IReadOnlyCollection<string>? mandateIds, string? actorUserId, string? reason,
        string? windowHoldId, string refusal, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Current-window attempts in review, or past <paramref name="maximumAttempts"/> and still open (read-only reconcile). Oldest first.</summary>
    Task<IReadOnlyList<ReleaseMandateReviewRow>> ListReviewAsync(int maximumAttempts, int limit, DateTimeOffset now, CancellationToken ct = default);
}

/// <summary>A held claim: the state it was taken from, the state it now holds, and the order it carries.</summary>
public sealed record ReleaseMandateClaim(string? PreviousState, string ClaimedState, ReleaseMandateOrder Order);

/// <summary>Keyset cursor and candidate: the window instant, tie-broken by allocation id.</summary>
public sealed record ReleaseMandateCandidate(DateTime ReleasesAt, string AllocationId);
