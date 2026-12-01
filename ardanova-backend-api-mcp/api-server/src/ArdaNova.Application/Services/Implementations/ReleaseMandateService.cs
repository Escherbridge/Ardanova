namespace ArdaNova.Application.Services.Implementations;

using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Enums;
using Microsoft.Extensions.Logging;

/// <summary>
/// Claim-then-call sweep over matured worker windows. Durable claim before every call, a fenced lease, a stored
/// request per attempt, and nothing recorded as released without AZOA's receipt.
/// See Services/Implementations/AGENTS.md §Release mandates.
/// </summary>
public sealed class ReleaseMandateService : IReleaseMandateService
{
    /// <summary>
    /// How long a claim fences other workers, and the retry backoff. Exceeds the worst case for one row:
    /// up to 16 node calls (reserve assets, liability candidates, 10 mandate pages, offer, accept) x 30 s timeout = 8 min.
    /// </summary>
    public static readonly TimeSpan ClaimLease = TimeSpan.FromMinutes(15);

    private const int ReviewLimit = 200;
    private const int DefaultPageSize = 50;
    private const int DefaultMaximumPerRun = 200;
    private const string TransportMissing = "No AZOA release-mandate transport is registered (value key or base URL missing).";

    /// <summary>Set when a window has been refused or unanswered for the attempt ceiling.</summary>
    public const string AttemptsExhausted = "ATTEMPTS_EXHAUSTED";

    /// <summary>Backoff between read-only reconciliations once the attempt ceiling is reached.</summary>
    public static readonly TimeSpan ReconcileBackoff = TimeSpan.FromHours(6);

    private readonly ReleaseMandateSwitch _switch;
    private readonly IReleaseMandateStore _store;
    private readonly IReleaseMandateNode? _node;
    private readonly ILogger<ReleaseMandateService> _logger;
    private readonly TimeProvider _clock;
    private readonly int _pageSize;
    private readonly int _maximumPerRun;
    private readonly ReleaseMandateLimits _limits;

    public ReleaseMandateService(
        ReleaseMandateSwitch releaseSwitch,
        IReleaseMandateStore store,
        IEnumerable<IReleaseMandateNode> nodes,
        ILogger<ReleaseMandateService> logger,
        ReleaseMandateLimits limits)
        : this(releaseSwitch, store, nodes, logger, TimeProvider.System, DefaultPageSize, DefaultMaximumPerRun, limits)
    {
    }

    /// <summary>Clock, page size, per-run bound and limits are explicit so tests can drive them.</summary>
    public ReleaseMandateService(
        ReleaseMandateSwitch releaseSwitch,
        IReleaseMandateStore store,
        IEnumerable<IReleaseMandateNode> nodes,
        ILogger<ReleaseMandateService> logger,
        TimeProvider clock,
        int pageSize,
        int maximumPerRun,
        ReleaseMandateLimits limits)
    {
        _switch = releaseSwitch ?? throw new ArgumentNullException(nameof(releaseSwitch));
        _store = store;
        _node = nodes.FirstOrDefault();
        _logger = logger;
        _clock = clock;
        _pageSize = pageSize;
        _maximumPerRun = maximumPerRun;
        _limits = limits ?? throw new ArgumentNullException(nameof(limits));
    }

    /// <inheritdoc />
    public ReleaseMandateCapability Capability => new(
        _switch.Enabled,
        _node is not null,
        !_switch.Enabled ? $"{ReleaseMandateSwitch.Key} is off." : _node is null ? TransportMissing : null);

    /// <inheritdoc />
    public async Task<ReleaseMandateRearm> RearmAsync(string allocationId, IReadOnlyCollection<string>? acknowledgedMandateIds = null,
        string? acknowledgedByUserId = null, string? reason = null, string? windowHoldId = null, CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow();
        var acknowledged = acknowledgedMandateIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList() ?? [];
        var trimmedReason = reason?.Trim();
        // Every refusal leaves an event: the store writes the ones it decides, this writes the ones decided here.
        async Task<ReleaseMandateRearm> Refuse(string refusal)
        {
            await _store.RecordRearmRefusalAsync(allocationId, acknowledgedMandateIds, acknowledgedByUserId, trimmedReason, windowHoldId, refusal, now, ct);
            return new(false, refusal);
        }

        if (!_switch.Enabled)
            return await Refuse(ReleaseMandateRearm.SwitchedOff);
        if (ReleaseMandateRearm.InputError(acknowledgedMandateIds, trimmedReason) is { } bounds)
            return await Refuse(bounds);
        if (acknowledged.Count == 0)
            return await Refuse(ReleaseMandateRearm.MandateIdsRequired);
        if (string.IsNullOrWhiteSpace(acknowledgedByUserId))
            return await Refuse(ReleaseMandateRearm.AcknowledgerRequired);
        if (string.IsNullOrWhiteSpace(trimmedReason))
            return await Refuse(ReleaseMandateRearm.ReasonRequired);
        return await _store.RearmAsync(allocationId, acknowledged, acknowledgedByUserId, trimmedReason, now, _limits.MaximumRearmsPer24Hours, windowHoldId, ct);
    }

    /// <inheritdoc />
    public async Task<ReleaseMandateReview> ListReviewAsync(CancellationToken ct = default)
    {
        // Oldest-updated first and oldest kept (longest-parked need attention first); the store orders by updatedAt then id; one extra row detects truncation.
        var rows = await _store.ListReviewAsync(_limits.MaximumAttempts, ReviewLimit + 1, _clock.GetUtcNow(), ct);
        return new(_switch.Enabled, rows.Take(ReviewLimit).ToList(), rows.Count > ReviewLimit);
    }

    /// <inheritdoc />
    public async Task<ReleaseMandateSweep> SweepAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        if (!_switch.Enabled)
            return ReleaseMandateSweep.Nothing;

        if (_node is null)
        {
            _logger.LogWarning("Release mandates are switched on but refused: {Reason}", TransportMissing);
            return ReleaseMandateSweep.Nothing;
        }

        // Every claim and transition is stamped with the clock as it reads THEN, shifted onto the sweep's
        // timeline, so a row claimed late in a long sweep still gets a full lease.
        var offset = now - _clock.GetUtcNow();
        DateTimeOffset Now() => _clock.GetUtcNow() + offset;

        var work = new List<string>();
        ReleaseMandateCandidate? cursor = null;
        // Keyset paging: each page continues after the last row seen, so nothing at the head starves the rest.
        while (work.Count < _maximumPerRun)
        {
            var page = await _store.ListCandidatesAsync(now, cursor, Math.Min(_pageSize, _maximumPerRun - work.Count), ct);
            work.AddRange(page.Select(candidate => candidate.AllocationId));
            if (page.Count < _pageSize)
                break;
            cursor = page[^1];
        }

        var budget = new ReleaseMandateCallBudget(_limits.MaximumNodeCallsPerSweep);
        int claimed = 0, activated = 0, released = 0, review = 0, ambiguous = 0, notReady = 0;
        foreach (var id in work)
        {
            ct.ThrowIfCancellationRequested();
            // Budget gate: a row is claimed (and so touched) only while node calls remain; the rest wait for the next sweep.
            if (budget.Exhausted)
            {
                _logger.LogWarning("Release mandate sweep stopped at its node-call budget ({Spent} calls); remaining windows wait for the next sweep.", budget.Spent);
                break;
            }

            var claim = await _store.TryClaimAsync(id, Now(), _limits.LeaseOverride ?? ClaimLease, ct);
            if (claim is null)
                continue;
            claimed++;

            var attempt = claim.Order.Attempt;
            var polling = claim.ClaimedState == ReleaseMandateStates.Active;
            var intentRecorded = attempt.PayloadHash is not null;
            async Task RecordIntent(ReleaseMandateIntent intent, CancellationToken token)
            {
                await _store.RecordIntentAsync(attempt.Id, attempt.LeaseToken, intent, token);
                intentRecorded = true;
            }
            // At the ceiling with a request already recorded, the node may hold that mandate: read, never send.
            // Sticky by count alone: the count includes the current claim, so the ceiling attempt still sends once; after it the row only reads.
            var reconciling = attempt.AttemptCount > _limits.MaximumAttempts && attempt.PayloadHash is not null;
            ReleaseMandateOutcome outcome;
            try
            {
                outcome = reconciling
                    ? await _node.ReconcileAsync(claim.Order, Now(), budget, ct)
                    : polling
                        ? await _node.ReadAsync(claim.Order, Now(), RecordIntent, budget, ct)
                        : await _node.EnsureMandateAsync(claim.Order, Now(), RecordIntent, budget, ct);
            }
            catch (ReleaseMandateLeaseLostException lost)
            {
                // Another worker owns the row now; this one sent nothing and records nothing.
                _logger.LogWarning(lost, "Release mandate for allocation {AllocationId} abandoned: the lease was lost.", id);
                continue;
            }

            if (!polling && !reconciling && attempt.AttemptCount >= _limits.MaximumAttempts
                && outcome.Kind is ReleaseMandateOutcomeKind.NotReady or ReleaseMandateOutcomeKind.Ambiguous)
            {
                // An unanswered request may have created a mandate: stop sending but keep reading the node (reconciling).
                outcome = outcome.Kind == ReleaseMandateOutcomeKind.Ambiguous && intentRecorded
                    ? ReleaseMandateOutcome.Ambiguous(outcome.MandateId,
                        $"Stopped sending after {attempt.AttemptCount} attempts; a mandate may be live on the node, so it is read-only checked: {outcome.Reason}", AttemptsExhausted)
                    : ReleaseMandateOutcome.NeedsReview(outcome.MandateId,
                        $"Gave up after {attempt.AttemptCount} attempts; last code {outcome.Code ?? "none"}: {outcome.Reason}", AttemptsExhausted);
            }

            var at = Now();
            var next = at + (outcome.Kind == ReleaseMandateOutcomeKind.Ambiguous && outcome.Code == AttemptsExhausted ? ReconcileBackoff : ClaimLease);
            async Task<bool> Complete(string? nextState, bool synced, ReleaseMandateAttemptResult result)
                => await _store.CompleteAsync(id, attempt.Id, attempt.LeaseToken, claim.ClaimedState, nextState, at, synced, result, ct);

            switch (outcome.Kind)
            {
                case ReleaseMandateOutcomeKind.Released:
                    if (await Complete(ReleaseMandateStates.Released, true,
                            new(ReleaseMandateAttemptState.RELEASED, outcome.MandateId, outcome.OperationId, null, null, null)))
                        released++;
                    break;
                case ReleaseMandateOutcomeKind.Active:
                    // Accepted and waiting on AZOA's own worker: PENDING with a mandate id, polled each lease.
                    if (await Complete(ReleaseMandateStates.Active, !polling,
                            new(ReleaseMandateAttemptState.PENDING, outcome.MandateId, null, null, null, next)) && !polling)
                        activated++;
                    break;
                case ReleaseMandateOutcomeKind.NeedsReview:
                    _logger.LogWarning("Release mandate for allocation {AllocationId} window {HoldId} needs review (mandate {MandateId}, code {Code}): {Reason}",
                        id, claim.Order.WorkerHoldId, outcome.MandateId, outcome.Code, outcome.Reason);
                    if (await Complete(ReleaseMandateStates.NeedsReview, true,
                            new(ReleaseMandateAttemptState.NEEDS_REVIEW, outcome.MandateId, null, outcome.Code, outcome.Reason, null)))
                        review++;
                    break;
                case ReleaseMandateOutcomeKind.NotReady:
                    // Definite: no mandate came of this attempt. Hand the mirror back; the attempt row backs off one lease.
                    _logger.LogWarning("Release mandate for allocation {AllocationId} window {HoldId} refused (code {Code}); retrying after backoff: {Reason}",
                        id, claim.Order.WorkerHoldId, outcome.Code, outcome.Reason);
                    await Complete(claim.PreviousState, false,
                        new(ReleaseMandateAttemptState.REFUSED, null, null, outcome.Code, outcome.Reason, next));
                    notReady++;
                    break;
                case ReleaseMandateOutcomeKind.Ambiguous:
                    // Unknown whether AZOA acted: stays claimed as UNKNOWN; the next attempt lists mandates, then resends the same request.
                    _logger.LogWarning("Release mandate for allocation {AllocationId} window {HoldId} outcome unknown (code {Code}); will retry: {Reason}",
                        id, claim.Order.WorkerHoldId, outcome.Code, outcome.Reason);
                    await Complete(claim.ClaimedState, false,
                        new(ReleaseMandateAttemptState.UNKNOWN, outcome.MandateId, null, outcome.Code, outcome.Reason, next));
                    ambiguous++;
                    break;
            }
        }

        return new ReleaseMandateSweep(claimed, activated, released, review, ambiguous, notReady);
    }
}
