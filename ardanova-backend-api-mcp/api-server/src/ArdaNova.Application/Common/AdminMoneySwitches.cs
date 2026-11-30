namespace ArdaNova.Application.Common;

using Microsoft.Extensions.Configuration;

/// <summary>Opt-in switches for admin ledger writes that claim money with no rail behind them. Absent or unparsable = off. See Common/AGENTS.md.</summary>
public static class AdminMoneySwitches
{
    public const string ManualLedgerKey = "Treasury:EnableManualLedger";
    public const string TrustProtectionKey = "Treasury:EnableTrustProtection";
    public const string IssuerAttestedPayKey = "CommercialDocuments:AllowIssuerAttestedPay";

    public const string ManualLedgerRefusal =
        "Manual treasury ledger entries are switched off: they record money no payment rail moved.";
    public const string TrustProtectionRefusal =
        "Trust protection payouts are switched off: no payment rail backs the promise.";
    public const string IssuerAttestedPayRefusal =
        "An invoice cannot be marked paid by its issuer: no payment rail confirmed the money.";
    public const string UnbindOpenValueRefusal =
        "This user has open value (settlement, hold or payout); unbinding the AZOA account now would strand it.";
    public const string ReconcileUnavailable =
        "Treasury reconciliation is unavailable: the AZOA node refuses tenant balance and holdings reads, "
        + "so ArdaNova's books cannot be checked against it.";

    public static bool IsOn(IConfiguration? configuration, string key)
        => configuration is not null && bool.TryParse(configuration[key], out var enabled) && enabled;
}
