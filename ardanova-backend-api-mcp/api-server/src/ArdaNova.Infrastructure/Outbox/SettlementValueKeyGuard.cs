namespace ArdaNova.Infrastructure.Outbox;

using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

/// <inheritdoc/>
/// <remarks>The row's own stamp is the source of truth; there is no configured pin. See Outbox/AGENTS.md §Value-key guard.</remarks>
public sealed class SettlementValueKeyGuard : ISettlementValueKeyGuard
{
    private readonly ArdaNovaDbContext _context;
    private readonly IAzoaValueKeyIdentity _identity;

    public SettlementValueKeyGuard(ArdaNovaDbContext context, IAzoaValueKeyIdentity identity)
    {
        _context = context;
        _identity = identity;
    }

    /// <inheritdoc/>
    public async Task<ValueKeyVerdict> CheckAsync(string settlementId, CancellationToken ct = default)
    {
        var stamps = await _context.EconomicSettlements
            .AsNoTracking()
            .Where(item => item.id == settlementId)
            .Select(item => new
            {
                Settlement = item.valueKeyFingerprint,
                Outbox = item.EconomicOutboxes.Select(outbox => outbox.valueKeyFingerprint).ToList(),
            })
            .FirstOrDefaultAsync(ct);

        return stamps is null
            ? ValueKeyVerdict.Unproven
            : ValueKeyRule.Evaluate(stamps.Settlement, stamps.Outbox, _identity.Fingerprint);
    }

    /// <inheritdoc/>
    public async Task<ValueKeyBlockedRows> CountBlockedAsync(CancellationToken ct = default)
    {
        var open = await _context.EconomicSettlements
            .AsNoTracking()
            .Where(item => item.status == EconomicSettlementStatus.PENDING_DISPATCH
                || item.status == EconomicSettlementStatus.SUBMITTED
                || item.status == EconomicSettlementStatus.AWAITING_RECONCILIATION)
            .Select(item => new
            {
                Settlement = item.valueKeyFingerprint,
                Outbox = item.EconomicOutboxes.Select(outbox => outbox.valueKeyFingerprint).ToList(),
                Attempted = item.submittedAt != null
                    || item.sendStartedAt != null
                    || item.EconomicOutboxes.Any(outbox => outbox.lastAttemptAt != null),
            })
            .ToListAsync(ct);

        var mismatched = 0;
        var unproven = 0;
        foreach (var row in open)
        {
            switch (ValueKeyRule.Evaluate(row.Settlement, row.Outbox, _identity.Fingerprint))
            {
                case ValueKeyVerdict.Mismatch:
                    mismatched++;
                    break;
                // An unstamped row nothing ever tried is stamped at its first claim, so it is not blocked.
                case ValueKeyVerdict.Unproven when row.Attempted:
                    unproven++;
                    break;
            }
        }

        // Open sale-back payouts count on the same surface; one counter, one rule.
        var openPayouts = await _context.PayoutRequests
            .AsNoTracking()
            .Where(item => item.status == PayoutStatus.PENDING || item.status == PayoutStatus.PROCESSING)
            .Select(item => new
            {
                Stamp = item.valueKeyFingerprint,
                Attempted = item.sendStartedAt != null
                    || item.processedAt != null
                    || item.conversionTxHash != null
                    || item.payoutTxHash != null
                    || item.status != PayoutStatus.PENDING,
            })
            .ToListAsync(ct);
        foreach (var row in openPayouts)
        {
            switch (ValueKeyRule.Evaluate(row.Stamp, Array.Empty<string?>(), _identity.Fingerprint))
            {
                case ValueKeyVerdict.Mismatch:
                    mismatched++;
                    break;
                case ValueKeyVerdict.Unproven when row.Attempted:
                    unproven++;
                    break;
            }
        }

        return new ValueKeyBlockedRows(mismatched, unproven);
    }
}
