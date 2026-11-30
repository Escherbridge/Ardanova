namespace ArdaNova.Application.Services.Implementations;

using ArdaNova.Application.Services.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>
/// Claim-then-call sweep over matured worker windows. Durable claim before every call, the same
/// request id per window, and nothing recorded as released without AZOA's receipt.
/// </summary>
public sealed class ReleaseMandateService : IReleaseMandateService
{
    /// <summary>How long a claim fences other workers; also the poll interval for an Active mandate.</summary>
    public static readonly TimeSpan ClaimLease = TimeSpan.FromMinutes(5);

    private const int DefaultPageSize = 50;
    private const int DefaultMaximumPerRun = 200;
    private const string TransportMissing = "No AZOA release-mandate transport is registered (value key or base URL missing).";

    private readonly ReleaseMandateSwitch _switch;
    private readonly IReleaseMandateStore _store;
    private readonly IReleaseMandateNode? _node;
    private readonly ILogger<ReleaseMandateService> _logger;
    private readonly int _pageSize;
    private readonly int _maximumPerRun;

    public ReleaseMandateService(
        ReleaseMandateSwitch releaseSwitch,
        IReleaseMandateStore store,
        IEnumerable<IReleaseMandateNode> nodes,
        ILogger<ReleaseMandateService> logger)
        : this(releaseSwitch, store, nodes, logger, DefaultPageSize, DefaultMaximumPerRun)
    {
    }

    /// <summary>Page size and per-run bound are explicit so tests can make the queue head matter.</summary>
    public ReleaseMandateService(
        ReleaseMandateSwitch releaseSwitch,
        IReleaseMandateStore store,
        IEnumerable<IReleaseMandateNode> nodes,
        ILogger<ReleaseMandateService> logger,
        int pageSize,
        int maximumPerRun)
    {
        _pageSize = pageSize;
        _maximumPerRun = maximumPerRun;
        _switch = releaseSwitch ?? throw new ArgumentNullException(nameof(releaseSwitch));
        _store = store;
        _node = nodes.FirstOrDefault();
        _logger = logger;
    }

    /// <inheritdoc />
    public ReleaseMandateCapability Capability => new(
        _switch.Enabled,
        _node is not null,
        !_switch.Enabled ? $"{ReleaseMandateSwitch.Key} is off." : _node is null ? TransportMissing : null);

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

        int claimed = 0, activated = 0, released = 0, refused = 0, ambiguous = 0, notReady = 0;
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

        foreach (var id in work)
        {
            ct.ThrowIfCancellationRequested();
            var claim = await _store.TryClaimAsync(id, now, ClaimLease, ct);
            if (claim is null)
                continue;
            claimed++;

            var polling = claim.ClaimedState == ReleaseMandateStates.Active;
            var outcome = polling
                ? await _node.ReadAsync(claim.Order, ct)
                : await _node.EnsureMandateAsync(claim.Order, ct);

            switch (outcome.Kind)
            {
                case ReleaseMandateOutcomeKind.Released:
                    if (await _store.TransitionAsync(id, claim.ClaimedState, ReleaseMandateStates.Released, now, synced: true, ct))
                        released++;
                    break;
                case ReleaseMandateOutcomeKind.Active when !polling:
                    if (await _store.TransitionAsync(id, claim.ClaimedState, ReleaseMandateStates.Active, now, synced: true, ct))
                        activated++;
                    break;
                case ReleaseMandateOutcomeKind.Refused:
                    _logger.LogWarning("AZOA refused the release mandate for allocation {AllocationId} window {HoldId}: {Reason}",
                        id, claim.Order.WorkerHoldId, outcome.Reason);
                    if (await _store.TransitionAsync(id, claim.ClaimedState, ReleaseMandateStates.Refused, now, synced: true, ct))
                        refused++;
                    break;
                case ReleaseMandateOutcomeKind.NotReady:
                    // Nothing was sent: the state is handed back and updatedAt backs the row off for one lease.
                    _logger.LogWarning("Release mandate for allocation {AllocationId} not sent: {Reason}", id, outcome.Reason);
                    await _store.TransitionAsync(id, claim.ClaimedState, claim.PreviousState, now, synced: false, ct);
                    notReady++;
                    break;
                case ReleaseMandateOutcomeKind.Ambiguous:
                    // Stays claimed; the next sweep after the lease resends the same request id.
                    _logger.LogWarning("Release mandate for allocation {AllocationId} outcome unknown; will retry: {Reason}",
                        id, outcome.Reason);
                    ambiguous++;
                    break;
            }
        }

        return new ReleaseMandateSweep(claimed, activated, released, refused, ambiguous, notReady);
    }
}
