using System.Collections.Concurrent;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArdaNova.Infrastructure.Azoa;

/// <summary>
/// Thread-safe deferral ledger tracking unconfigured AZOA shared-node transport,
/// Identomat KYC vendor keys, and live bank payout rail credentials so unlocked
/// product gates operate transparently without crashing startup or masking gaps.
/// </summary>
public sealed class AzoaDeferralLedger : IAzoaDeferralLedger
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<AzoaDeferralLedger> _logger;
    private readonly IHostEnvironment? _environment;
    private readonly ConcurrentDictionary<string, ProviderDeferralEntryDto> _entries = new(StringComparer.Ordinal);

    public AzoaDeferralLedger(
        IConfiguration configuration,
        ILogger<AzoaDeferralLedger>? logger = null,
        IHostEnvironment? environment = null)
    {
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _logger = logger ?? NullLogger<AzoaDeferralLedger>.Instance;
        _environment = environment;

        EvaluateAndRecordConfiguredGaps();
    }

    public IReadOnlyList<ProviderDeferralEntryDto> EvaluateAndRecordConfiguredGaps()
    {
        EvaluateAzoaNodeTransport();
        EvaluateIdentomatCredentials();
        EvaluateLiveBankPayoutCredentials();
        EvaluateCommercialLinkSigningKey();
        return GetEntries();
    }

    public ProviderDeferralEntryDto RecordDeferral(
        string provider,
        string capability,
        string reasonCode,
        string message,
        IReadOnlyList<string> missingConfigurationKeys,
        string status = "deferred")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(capability);
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        var key = BuildKey(provider, reasonCode);
        var normalizedKeys = missingConfigurationKeys
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var now = DateTime.UtcNow;
        var shouldLogWarning = false;

        var entry = _entries.AddOrUpdate(
            key,
            _ =>
            {
                shouldLogWarning = string.Equals(status, "deferred", StringComparison.OrdinalIgnoreCase);
                return new ProviderDeferralEntryDto(
                    Id: $"def_{provider.ToLowerInvariant()}_{reasonCode.ToLowerInvariant()}",
                    Provider: provider,
                    Capability: capability,
                    ReasonCode: reasonCode,
                    Message: message,
                    MissingConfigurationKeys: normalizedKeys,
                    LoggedAt: now,
                    Status: status);
            },
            (_, existing) =>
            {
                if (!string.Equals(existing.Status, "deferred", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(status, "deferred", StringComparison.OrdinalIgnoreCase))
                {
                    shouldLogWarning = true;
                }

                return existing with
                {
                    Capability = capability,
                    Message = message,
                    MissingConfigurationKeys = normalizedKeys,
                    Status = status,
                    LoggedAt = shouldLogWarning ? now : existing.LoggedAt
                };
            });

        if (shouldLogWarning)
        {
            _logger.LogWarning(
                "AZOA/vendor deferral logged [{ReasonCode}] for {Provider} ({Capability}) in {Environment}: {Message}. Missing keys: {MissingKeys}",
                reasonCode,
                provider,
                capability,
                _environment?.EnvironmentName ?? "Unknown",
                message,
                normalizedKeys.Length == 0 ? "(none)" : string.Join(", ", normalizedKeys));
        }

        return entry;
    }

    public void MarkResolved(string provider, string reasonCode)
    {
        var key = BuildKey(provider, reasonCode);
        if (_entries.TryGetValue(key, out var existing)
            && !string.Equals(existing.Status, "resolved", StringComparison.OrdinalIgnoreCase))
        {
            _entries[key] = existing with
            {
                Status = "resolved",
                MissingConfigurationKeys = Array.Empty<string>(),
                LoggedAt = DateTime.UtcNow
            };
        }
    }

    public IReadOnlyList<ProviderDeferralEntryDto> GetEntries()
    {
        return _entries.Values
            .OrderBy(e => e.Provider, StringComparer.Ordinal)
            .ThenBy(e => e.ReasonCode, StringComparer.Ordinal)
            .ToArray();
    }

    public bool HasUnresolvedDeferral(string reasonCode)
    {
        return _entries.Values.Any(e =>
            string.Equals(e.ReasonCode, reasonCode, StringComparison.Ordinal)
            && string.Equals(e.Status, "deferred", StringComparison.OrdinalIgnoreCase));
    }

    private void EvaluateAzoaNodeTransport()
    {
        var missing = new List<string>();
        var baseUrl = FirstNonEmpty("Azoa:BaseUrl", "AZOA_BASE_URL");
        if (string.IsNullOrWhiteSpace(baseUrl) || !Uri.TryCreate(baseUrl, UriKind.Absolute, out _))
        {
            missing.Add("Azoa:BaseUrl");
        }

        var tenantId = FirstNonEmpty("Azoa:TenantId", "AZOA_TENANT_ID");
        if (string.IsNullOrWhiteSpace(tenantId) || !Guid.TryParse(tenantId, out _))
        {
            missing.Add("Azoa:TenantId");
        }

        var custodyKey = FirstNonEmpty("Azoa:CustodyApiKey", "AZOA_CUSTODY_API_KEY");
        if (string.IsNullOrWhiteSpace(custodyKey))
        {
            missing.Add("Azoa:CustodyApiKey");
        }

        var valueKey = FirstNonEmpty("Azoa:ValueApiKey", "AZOA_VALUE_API_KEY");
        if (string.IsNullOrWhiteSpace(valueKey))
        {
            missing.Add("Azoa:ValueApiKey");
        }

        if (missing.Count > 0)
        {
            RecordDeferral(
                provider: "AZOA",
                capability: "shared-node-transport",
                reasonCode: AzoaDeferralReasons.AzoaNodeTransportUnconfigured,
                message: "AZOA shared-node transport URL, tenant ID, or service API keys are not configured; custodial and on-chain dispatch remains deferred.",
                missingConfigurationKeys: missing);
        }
        else
        {
            MarkResolved("AZOA", AzoaDeferralReasons.AzoaNodeTransportUnconfigured);
        }
    }

    private void EvaluateIdentomatCredentials()
    {
        var missing = new List<string>();
        var baseUrl = FirstNonEmpty("Azoa:Identomat:BaseUrl", "Identomat:BaseUrl", "IDENTOMAT_BASE_URL");
        if (string.IsNullOrWhiteSpace(baseUrl) || !Uri.TryCreate(baseUrl, UriKind.Absolute, out _))
        {
            missing.Add("Azoa:Identomat:BaseUrl");
        }

        var apiKey = FirstNonEmpty("Azoa:Identomat:ApiKey", "Identomat:ApiKey", "IDENTOMAT_API_KEY");
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            missing.Add("Azoa:Identomat:ApiKey");
        }

        if (missing.Count > 0)
        {
            RecordDeferral(
                provider: "Identomat",
                capability: "kyc-verification",
                reasonCode: AzoaDeferralReasons.IdentomatVendorCredentialsPending,
                message: "Identomat KYC vendor credentials are pending; KYC sessions record structured deferral status and signed sandbox preview links.",
                missingConfigurationKeys: missing);
        }
        else
        {
            MarkResolved("Identomat", AzoaDeferralReasons.IdentomatVendorCredentialsPending);
        }
    }

    private void EvaluateLiveBankPayoutCredentials()
    {
        var missing = new List<string>();
        var mode = FirstNonEmpty("Azoa:Mode") ?? "Simulated";
        if (!string.Equals(mode, "Live", StringComparison.OrdinalIgnoreCase))
        {
            missing.Add("Azoa:Mode=Live");
        }

        var bankApiKey = FirstNonEmpty(
            "Azoa:CashOut:VendorApiKey",
            "Azoa:Banking:ApiKey",
            "Azoa:Fiat:BankPayoutApiKey",
            "LIVE_BANK_PAYOUT_API_KEY");
        if (string.IsNullOrWhiteSpace(bankApiKey))
        {
            missing.Add("Azoa:CashOut:VendorApiKey");
        }

        var settlementAccount = FirstNonEmpty(
            "Azoa:CashOut:SettlementAccountId",
            "Azoa:Banking:SettlementAccountId",
            "Azoa:Fiat:SettlementAccountId");
        if (string.IsNullOrWhiteSpace(settlementAccount))
        {
            missing.Add("Azoa:CashOut:SettlementAccountId");
        }

        if (missing.Count > 0)
        {
            RecordDeferral(
                provider: "BankingRail",
                capability: "live-bank-payout",
                reasonCode: AzoaDeferralReasons.LiveBankPayoutCredentialsPending,
                message: "Live bank payout vendor credentials or Live economy mode are not configured; cash-out bank settlement remains in quote/deferred state.",
                missingConfigurationKeys: missing);
        }
        else
        {
            MarkResolved("BankingRail", AzoaDeferralReasons.LiveBankPayoutCredentialsPending);
        }
    }

    private void EvaluateCommercialLinkSigningKey()
    {
        var hmacKey = FirstNonEmpty(
            "CommercialLinks:HmacKey",
            "Azoa:CommercialLinks:HmacKey",
            "ACTOR_ASSERTION_HMAC_KEY");

        if (string.IsNullOrWhiteSpace(hmacKey))
        {
            RecordDeferral(
                provider: "ArdaNovaCommercialLinks",
                capability: "signed-access-link-hmac",
                reasonCode: AzoaDeferralReasons.CommercialLinkSigningKeyFallback,
                message: "CommercialLinks:HmacKey is unset; signed access links work only in Development/Test (fallback key) and are refused everywhere else.",
                missingConfigurationKeys: new[] { "CommercialLinks:HmacKey" });
        }
        else
        {
            MarkResolved("ArdaNovaCommercialLinks", AzoaDeferralReasons.CommercialLinkSigningKeyFallback);
        }
    }

    private string? FirstNonEmpty(params string[] keys)
    {
        foreach (var key in keys)
        {
            var value = _configuration[key];
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }

    private static string BuildKey(string provider, string reasonCode)
        => $"{provider}::{reasonCode}";
}
