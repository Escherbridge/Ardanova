namespace ArdaNova.Infrastructure.Outbox;

using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <inheritdoc/>
/// <remarks>The row's own stamp is the source of truth, same rule as the settlement guard. See Outbox/AGENTS.md §Value-key guard.</remarks>
public sealed class PayoutValueKeyGuard : IPayoutValueKeyGuard
{
    private readonly ArdaNovaDbContext _context;
    private readonly IAzoaValueKeyIdentity _identity;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PayoutValueKeyGuard> _logger;

    public PayoutValueKeyGuard(
        ArdaNovaDbContext context,
        IAzoaValueKeyIdentity identity,
        TimeProvider timeProvider,
        ILogger<PayoutValueKeyGuard> logger)
    {
        _context = context;
        _identity = identity;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task<ValueKeyVerdict> PrepareSendAsync(PayoutRequest payout, CancellationToken ct = default)
    {
        var currentKey = _identity.Fingerprint;
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (currentKey.Length > 0)
        {
            // Only a row nothing ever tried takes the running key; durable fields decide, never the in-memory entity.
            await _context.PayoutRequests
                .Where(item => item.id == payout.id
                    && item.valueKeyFingerprint == null
                    && item.status == PayoutStatus.PENDING
                    && item.sendStartedAt == null
                    && item.processedAt == null
                    && item.conversionTxHash == null
                    && item.payoutTxHash == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.valueKeyFingerprint, currentKey), ct);

            // Before the outbound call, and only for a row the running key owns.
            await _context.PayoutRequests
                .Where(item => item.id == payout.id && item.valueKeyFingerprint == currentKey)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.sendStartedAt, now), ct);
        }

        var stored = await ReadAsync(payout.id, ct);
        if (stored is not null)
        {
            payout.valueKeyFingerprint = stored.Stamp;
            payout.sendStartedAt = stored.SendStartedAt;
        }

        var verdict = stored is null
            ? ValueKeyVerdict.Unproven
            : ValueKeyRule.Evaluate(stored.Stamp, Array.Empty<string?>(), currentKey);
        return Log(payout.id, "send", verdict);
    }

    /// <inheritdoc/>
    public async Task<ValueKeyVerdict> CheckAsync(PayoutRequest payout, CancellationToken ct = default)
    {
        var stored = await ReadAsync(payout.id, ct);
        if (stored is null)
            return Log(payout.id, "read", ValueKeyVerdict.Unproven);

        if (string.IsNullOrEmpty(stored.Stamp) && !stored.Attempted)
            return ValueKeyVerdict.Matches;

        return Log(payout.id, "read", ValueKeyRule.Evaluate(stored.Stamp, Array.Empty<string?>(), _identity.Fingerprint));
    }

    private ValueKeyVerdict Log(string payoutId, string operation, ValueKeyVerdict verdict)
    {
        if (verdict != ValueKeyVerdict.Matches)
            _logger.LogCritical(
                "Sale {PayoutRequestId}: {Operation} refused by the value-key guard ({Verdict}); nothing was sent or read and no units were returned. "
                + "Restore the key that sent it.",
                payoutId,
                operation,
                verdict);
        return verdict;
    }

    private Task<StoredStamp?> ReadAsync(string payoutId, CancellationToken ct)
        => _context.PayoutRequests
            .AsNoTracking()
            .Where(item => item.id == payoutId)
            .Select(item => new StoredStamp(
                item.valueKeyFingerprint,
                item.sendStartedAt,
                item.sendStartedAt != null
                    || item.processedAt != null
                    || item.conversionTxHash != null
                    || item.payoutTxHash != null
                    || item.status != PayoutStatus.PENDING))
            .FirstOrDefaultAsync(ct);

    private sealed record StoredStamp(string? Stamp, DateTime? SendStartedAt, bool Attempted);
}
