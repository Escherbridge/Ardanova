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
    /// Operator re-arm: moves a NeedsReview window back to Held so the next sweep looks again. No public route.
    /// Acknowledged revoked/cancelled mandate ids are recorded with who acknowledged them; only then may the window offer again.
    /// </summary>
    Task<ReleaseMandateRearm> RearmAsync(string allocationId, IReadOnlyCollection<string>? acknowledgedMandateIds = null,
        string? acknowledgedByUserId = null, CancellationToken ct = default);
}

/// <summary>Re-arm answer: done, or refused with the reason.</summary>
public sealed record ReleaseMandateRearm(bool Rearmed, string? Refusal)
{
    public const string AcknowledgerRequired = "Acknowledging a revoked or cancelled mandate needs the user who acknowledged it.";
    public const string SwitchedOff = "Release mandates are switched off.";
    public const string NotInReview = "The window is not in review.";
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

/// <summary>The request the node call will carry, persisted BEFORE the call so a retry resends the same request id.</summary>
public sealed record ReleaseMandateIntent(string RequestKey, DateTimeOffset ExpiresAt, string PayloadHash);

/// <summary>The durable attempt row as a claim saw it.</summary>
public sealed record ReleaseMandateAttemptSnapshot(
    string Id, string RequestKey, int AttemptCount, DateTimeOffset? ExpiresAt, string? PayloadHash, string? FailureCode, string? MandateId);

/// <summary>One worker window a claim handed to the node port. Built only from the locked row.</summary>
public sealed record ReleaseMandateOrder(
    string AllocationId,
    string ChainType,
    string WorkerHoldId,
    DateTimeOffset NotBefore,
    string? RecipientAvatarId,
    string? RecipientWalletId,
    string? RecipientWalletAddress,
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
        Func<ReleaseMandateIntent, CancellationToken, Task> recordIntent, CancellationToken ct = default);

    /// <summary>Reads the window's mandate for AZOA's receipt.</summary>
    Task<ReleaseMandateOutcome> ReadAsync(ReleaseMandateOrder order, DateTimeOffset now,
        Func<ReleaseMandateIntent, CancellationToken, Task> recordIntent, CancellationToken ct = default);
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

    /// <summary>Commits the exact request an attempt is about to send. Always precedes the offer call.</summary>
    Task RecordIntentAsync(string attemptId, ReleaseMandateIntent intent, CancellationToken ct = default);

    /// <summary>Locks the row and moves the mirror from <paramref name="expectedState"/> only, writing the attempt result. False when the row moved on.</summary>
    Task<bool> CompleteAsync(string allocationId, string expectedState, string? nextState, DateTimeOffset now, bool synced,
        ReleaseMandateAttemptResult result, CancellationToken ct = default);

    /// <summary>Operator re-arm under the row lock: records acknowledgements, resets the attempt, returns the mirror to Held.</summary>
    Task<ReleaseMandateRearm> RearmAsync(string allocationId, IReadOnlyCollection<string> acknowledgedMandateIds,
        string? acknowledgedByUserId, DateTimeOffset now, CancellationToken ct = default);
}

/// <summary>A held claim: the state it was taken from, the state it now holds, and the order it carries.</summary>
public sealed record ReleaseMandateClaim(string? PreviousState, string ClaimedState, ReleaseMandateOrder Order);

/// <summary>Keyset cursor and candidate: the window instant, tie-broken by allocation id.</summary>
public sealed record ReleaseMandateCandidate(DateTime ReleasesAt, string AllocationId);
