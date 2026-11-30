namespace ArdaNova.Application.Services.Implementations;

using ArdaNova.Application.Services.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>
/// Claim-then-call sweep over matured worker windows. Durable claim before every call, a stable
/// request per (window, expiry period), and nothing recorded as released without AZOA's receipt.
/// See Services/Implementations/AGENTS.md §Release mandates.
/// </summary>
public sealed class ReleaseMandateService : IReleaseMandateService
{
    /// <summary>
    /// How long a claim fences other workers, and the retry backoff. Exceeds the worst case for one row:
    /// up to 16 node calls (reserve assets, liability candidates, 10 mandate pages, offer, accept) x 30 s timeout = 8 min.
    /// </summary>
    public static readonly TimeSpan ClaimLease = TimeSpan.FromMinutes(15);

    private const int DefaultPageSize = 50;
    private const int DefaultMaximumPerRun = 200;
    private const string TransportMissing = "No AZOA release-mandate transport is registered (value key or base URL missing).";

    private readonly ReleaseMandateSwitch _switch;
    private readonly IReleaseMandateStore _store;
    private readonly IReleaseMandateNode? _node;
    private readonly ILogger<ReleaseMandateService> _logger;
    private readonly TimeProvider _clock;
    private readonly int _pageSize;
    private readonly int _maximumPerRun;

    public ReleaseMandateService(
        ReleaseMandateSwitch releaseSwitch,
        IReleaseMandateStore store,
        IEnumerable<IReleaseMandateNode> nodes,
        ILogger<ReleaseMandateService> logger)
        : this(releaseSwitch, store, nodes, logger, TimeProvider.System, DefaultPageSize, DefaultMaximumPerRun)
    {
    }

    /// <summary>Clock, page size and per-run bound are explicit so tests can drive them.</summary>
    public ReleaseMandateService(
        ReleaseMandateSwitch releaseSwitch,
        IReleaseMandateStore store,
        IEnumerable<IReleaseMandateNode> nodes,
        ILogger<ReleaseMandateService> logger,
        TimeProvider clock,
        int pageSize,
        int maximumPerRun)
    {
        _switch = releaseSwitch ?? throw new ArgumentNullException(nameof(releaseSwitch));
        _store = store;
        _node = nodes.FirstOrDefault();
        _logger = logger;
        _clock = clock;
        _pageSize = pageSize;
        _maximumPerRun = maximumPerRun;
    }

    /// <inheritdoc />
    public ReleaseMandateCapability Capability => new(
        _switch.Enabled,
        _node is not null,
        !_switch.Enabled ? $"{ReleaseMandateSwitch.Key} is off." : _node is null ? TransportMissing : null);

    /// <inheritdoc />
    public async Task<ReleaseMandateRearm> RearmAsync(string allocationId, IReadOnlyCollection<string>? acknowledgedMandateIds = null,
        CancellationToken ct = default)
    {
        if (acknowledgedMandateIds is { Count: > 0 })
            return new(false, ReleaseMandateRearm.AcknowledgementNeedsSchema);
        return await _store.TransitionAsync(allocationId, ReleaseMandateStates.NeedsReview, AzoaHoldStates.Held, _clock.GetUtcNow(), synced: false, ct)
            ? new(true, null)
            : new(false, "The window is not in review.");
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
            var page = await _store.ListCandidatesAsync(now, ClaimLease, cursor, Math.Min(_pageSize, _maximumPerRun - work.Count), ct);
            work.AddRange(page.Select(candidate => candidate.AllocationId));
            if (page.Count < _pageSize)
                break;
            cursor = page[^1];
        }

        int claimed = 0, activated = 0, released = 0, review = 0, ambiguous = 0, notReady = 0;
        foreach (var id in work)
        {
            ct.ThrowIfCancellationRequested();
            var claim = await _store.TryClaimAsync(id, Now(), ClaimLease, ct);
            if (claim is null)
                continue;
            claimed++;

            var polling = claim.ClaimedState == ReleaseMandateStates.Active;
            var outcome = polling
                ? await _node.ReadAsync(claim.Order, Now(), ct)
                : await _node.EnsureMandateAsync(claim.Order, Now(), ct);

            switch (outcome.Kind)
            {
                case ReleaseMandateOutcomeKind.Released:
                    if (await _store.TransitionAsync(id, claim.ClaimedState, ReleaseMandateStates.Released, Now(), synced: true, ct))
                        released++;
                    break;
                case ReleaseMandateOutcomeKind.Active when !polling:
                    if (await _store.TransitionAsync(id, claim.ClaimedState, ReleaseMandateStates.Active, Now(), synced: true, ct))
                        activated++;
                    break;
                case ReleaseMandateOutcomeKind.NeedsReview:
                    _logger.LogWarning("Release mandate for allocation {AllocationId} window {HoldId} needs review (mandate {MandateId}): {Reason}",
                        id, claim.Order.WorkerHoldId, outcome.MandateId, outcome.Reason);
                    if (await _store.TransitionAsync(id, claim.ClaimedState, ReleaseMandateStates.NeedsReview, Now(), synced: true, ct))
                        review++;
                    break;
                case ReleaseMandateOutcomeKind.NotReady:
                    // No mandate came of this attempt: hand the state back; updatedAt backs the row off one lease.
                    _logger.LogWarning("Release mandate for allocation {AllocationId} window {HoldId} not ready; retrying after backoff: {Reason}",
                        id, claim.Order.WorkerHoldId, outcome.Reason);
                    await _store.TransitionAsync(id, claim.ClaimedState, claim.PreviousState, Now(), synced: false, ct);
                    notReady++;
                    break;
                case ReleaseMandateOutcomeKind.Ambiguous:
                    // Stays claimed; after the lease the next sweep adopts or resends the same request.
                    _logger.LogWarning("Release mandate for allocation {AllocationId} outcome unknown; will retry: {Reason}",
                        id, outcome.Reason);
                    ambiguous++;
                    break;
            }
        }

        return new ReleaseMandateSweep(claimed, activated, released, review, ambiguous, notReady);
    }
}
