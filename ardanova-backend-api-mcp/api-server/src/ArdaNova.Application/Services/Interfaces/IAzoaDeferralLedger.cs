using ArdaNova.Application.DTOs;

namespace ArdaNova.Application.Services.Interfaces;

/// <summary>
/// Structured deferral ledger tracking missing external AZOA / vendor credentials
/// so feature gates can stay enabled without crashing deployment startup or hiding gaps.
/// </summary>
public interface IAzoaDeferralLedger
{
    /// <summary>
    /// Evaluates active configuration keys and records/updates structured deferral entries
    /// for unconfigured shared-node transport, Identomat KYC credentials, or live payout rails.
    /// </summary>
    IReadOnlyList<ProviderDeferralEntryDto> EvaluateAndRecordConfiguredGaps();

    /// <summary>
    /// Records or updates a structured deferral entry for a provider capability.
    /// </summary>
    ProviderDeferralEntryDto RecordDeferral(
        string provider,
        string capability,
        string reasonCode,
        string message,
        IReadOnlyList<string> missingConfigurationKeys,
        string status = "deferred");

    /// <summary>
    /// Marks a previously deferred capability as resolved when credentials become available.
    /// </summary>
    void MarkResolved(string provider, string reasonCode);

    /// <summary>
    /// Returns a snapshot of all recorded deferral ledger entries.
    /// </summary>
    IReadOnlyList<ProviderDeferralEntryDto> GetEntries();

    /// <summary>
    /// Returns true if an unresolved ("deferred") entry exists for the specified reason code.
    /// </summary>
    bool HasUnresolvedDeferral(string reasonCode);
}
