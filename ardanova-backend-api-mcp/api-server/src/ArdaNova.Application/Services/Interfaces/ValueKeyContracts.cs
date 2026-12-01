namespace ArdaNova.Application.Services.Interfaces;

using ArdaNova.Domain.Models.Entities;

/// <summary>The non-reversible fingerprint of the AZOA value key this process runs with; empty when none is configured.</summary>
public interface IAzoaValueKeyIdentity
{
    string Fingerprint { get; }
}

/// <summary>Whether a settlement row's recorded value key is the key this process holds.</summary>
public enum ValueKeyVerdict
{
    /// <summary>Every stamp on the row equals the running key's fingerprint.</summary>
    Matches,

    /// <summary>The row was stamped under another key (or the running key is absent): nothing may be sent or read for it.</summary>
    Mismatch,

    /// <summary>The row carries no stamp, so no key can be shown to have sent it: nothing may be sent or read for it.</summary>
    Unproven,
}

/// <summary>Open rows the guard refuses, split by why.</summary>
public sealed record ValueKeyBlockedRows(int Mismatched, int Unproven)
{
    public int Total => Mismatched + Unproven;
}

/// <summary>The per-row value-key check every settlement send and receipt read passes through. See Azoa/AGENTS.md §Key rotation.</summary>
public interface ISettlementValueKeyGuard
{
    /// <summary>Compares the settlement's stored stamp with the running key; an absent row is Unproven.</summary>
    Task<ValueKeyVerdict> CheckAsync(string settlementId, CancellationToken ct = default);

    /// <summary>Open settlements (PENDING_DISPATCH, SUBMITTED, AWAITING_RECONCILIATION) and open sale-back payouts (PENDING, PROCESSING) the guards refuse right now.</summary>
    Task<ValueKeyBlockedRows> CountBlockedAsync(CancellationToken ct = default);
}

/// <summary>The per-row value-key check every sale-back send and receipt read passes through. See Implementations/AGENTS.md §Sale-back value key.</summary>
public interface IPayoutValueKeyGuard
{
    /// <summary>
    /// Stamps a never-attempted row with the running key and records the send start, then compares; refreshes both fields on
    /// <paramref name="payout"/> so a later full-row update cannot erase them. Call immediately before the outbound send.
    /// </summary>
    Task<ValueKeyVerdict> PrepareSendAsync(PayoutRequest payout, CancellationToken ct = default);

    /// <summary>Read-only comparison for a receipt read or cancel; a never-attempted unstamped row holds nothing at the node, so it matches.</summary>
    Task<ValueKeyVerdict> CheckAsync(PayoutRequest payout, CancellationToken ct = default);
}

/// <summary>The one comparison, shared by the guard's per-row check and its count so they cannot disagree.</summary>
public static class ValueKeyRule
{
    /// <summary>Stamps on the settlement and every outbox row against the running fingerprint; any disagreement is a Mismatch.</summary>
    public static ValueKeyVerdict Evaluate(string? settlementStamp, IEnumerable<string?> outboxStamps, string currentFingerprint)
    {
        var stamps = outboxStamps.Append(settlementStamp)
            .Where(stamp => !string.IsNullOrEmpty(stamp))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (stamps.Count == 0)
            return ValueKeyVerdict.Unproven;

        return !string.IsNullOrEmpty(currentFingerprint)
            && stamps.Count == 1
            && string.Equals(stamps[0], currentFingerprint, StringComparison.Ordinal)
                ? ValueKeyVerdict.Matches
                : ValueKeyVerdict.Mismatch;
    }

    /// <summary>One outbox row, the usual shape.</summary>
    public static ValueKeyVerdict Evaluate(string? settlementStamp, string? outboxStamp, string currentFingerprint)
        => Evaluate(settlementStamp, new[] { outboxStamp }, currentFingerprint);
}
