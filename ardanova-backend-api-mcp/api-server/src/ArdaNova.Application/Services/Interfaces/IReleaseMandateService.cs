namespace ArdaNova.Application.Services.Interfaces;

using Microsoft.Extensions.Configuration;

/// <summary>Releases matured worker windows by asking AZOA for a release mandate (contract A16, ledger P4-04).</summary>
public interface IReleaseMandateService
{
    /// <summary>What the running configuration will do; agrees with what <see cref="SweepAsync"/> enforces.</summary>
    ReleaseMandateCapability Capability { get; }

    /// <summary>One bounded pass over worker windows: claim, call AZOA, record its answer. Off = no reads, no calls.</summary>
    Task<ReleaseMandateSweep> SweepAsync(DateTimeOffset now, CancellationToken ct = default);

    /// <summary>
    /// Operator re-arm: moves a NeedsReview window back to Held so the next sweep looks again. No public route.
    /// It cannot acknowledge a Revoked/Cancelled mandate (nowhere to record it), so such a window stops again.
    /// </summary>
    Task<ReleaseMandateRearm> RearmAsync(string allocationId, IReadOnlyCollection<string>? acknowledgedMandateIds = null,
        CancellationToken ct = default);
}

/// <summary>Re-arm answer: done, or refused with the reason.</summary>
public sealed record ReleaseMandateRearm(bool Rearmed, string? Refusal)
{
    public const string AcknowledgementNeedsSchema =
        "Acknowledging a revoked or cancelled mandate needs the release-attempt table to record the acknowledgement; "
        + "until it exists a revoked window stays in review.";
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

    /// <summary>AZOA reported a terminal mandate (Revoked, Cancelled, expired) or a conflict. Waits for an operator re-arm.</summary>
    public const string NeedsReview = "ReleaseMandateNeedsReview";

    /// <summary>AZOA's receipt says the window was released to the worker's wallet.</summary>
    public const string Released = "Released";
}

/// <summary>One worker window a claim handed to the node port. Built only from the locked row.</summary>
public sealed record ReleaseMandateOrder(
    string AllocationId,
    string ChainType,
    string WorkerHoldId,
    DateTimeOffset NotBefore,
    string? RecipientAvatarId,
    string? RecipientWalletId,
    string? RecipientWalletAddress);

/// <summary>What the node said, sorted by what the local mirror may do with it.</summary>
public enum ReleaseMandateOutcomeKind
{
    /// <summary>Mandate accepted and Active; release still to come.</summary>
    Active,

    /// <summary>AZOA's receipt: mandate completed with an operation id.</summary>
    Released,

    /// <summary>Terminal on AZOA, or a conflict retrying cannot fix. Operator re-arms.</summary>
    NeedsReview,

    /// <summary>Unknown whether AZOA acted (timeout, 5xx, rate limit). Retry with the same key after the lease.</summary>
    Ambiguous,

    /// <summary>No mandate exists from this attempt (refused before or by the node, transiently). Retry after backoff.</summary>
    NotReady,
}

/// <summary>The node port's answer for one window.</summary>
public sealed record ReleaseMandateOutcome(ReleaseMandateOutcomeKind Kind, string? MandateId, string? OperationId, string? Reason)
{
    public static ReleaseMandateOutcome NotReady(string reason) => new(ReleaseMandateOutcomeKind.NotReady, null, null, reason);
    public static ReleaseMandateOutcome Ambiguous(string? mandateId, string reason) => new(ReleaseMandateOutcomeKind.Ambiguous, mandateId, null, reason);
    public static ReleaseMandateOutcome NeedsReview(string? mandateId, string reason) => new(ReleaseMandateOutcomeKind.NeedsReview, mandateId, null, reason);
}

/// <summary>AZOA's <c>api/hold-release-mandates</c> door. Within one expiry period every call for a window sends the same request id and bytes.</summary>
public interface IReleaseMandateNode
{
    /// <summary>Adopts an existing mandate for the window, else offers and accepts one.</summary>
    Task<ReleaseMandateOutcome> EnsureMandateAsync(ReleaseMandateOrder order, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Reads the window's mandate for AZOA's receipt.</summary>
    Task<ReleaseMandateOutcome> ReadAsync(ReleaseMandateOrder order, DateTimeOffset now, CancellationToken ct = default);
}

/// <summary>Row-locked claims and transitions over worker windows.</summary>
public interface IReleaseMandateStore
{
    /// <summary>
    /// Releasable rows only (matured, gate-liquid, open state, lease/backoff elapsed), ordered by (window, id)
    /// and paged by keyset after <paramref name="after"/>, so unclaimable rows never hold the head of the queue.
    /// </summary>
    Task<IReadOnlyList<ReleaseMandateCandidate>> ListCandidatesAsync(DateTimeOffset now, TimeSpan lease,
        ReleaseMandateCandidate? after, int limit, CancellationToken ct = default);

    /// <summary>Locks the row, re-checks maturity, state and lease, and stamps the claim. Null when not claimable.</summary>
    Task<ReleaseMandateClaim?> TryClaimAsync(string allocationId, DateTimeOffset now, TimeSpan lease, CancellationToken ct = default);

    /// <summary>Locks the row and moves it from <paramref name="expectedState"/> only. False when the row moved on.</summary>
    Task<bool> TransitionAsync(string allocationId, string expectedState, string? nextState, DateTimeOffset now, bool synced, CancellationToken ct = default);
}

/// <summary>A held claim: the state it was taken from, the state it now holds, and the order it carries.</summary>
public sealed record ReleaseMandateClaim(string? PreviousState, string ClaimedState, ReleaseMandateOrder Order);

/// <summary>Keyset cursor and candidate: the window instant, tie-broken by allocation id.</summary>
public sealed record ReleaseMandateCandidate(DateTime ReleasesAt, string AllocationId);
