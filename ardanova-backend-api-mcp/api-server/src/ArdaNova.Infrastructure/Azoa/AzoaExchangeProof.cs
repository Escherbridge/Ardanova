namespace ArdaNova.Infrastructure.Azoa;

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Infrastructure.Outbox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>Reads <c>Azoa:Exchange</c> into a validated <see cref="ExchangeAdmissionPolicy"/>; a bad combination fails boot.</summary>
/// <remarks>Each key parsed by hand, blank meaning the documented default (the promoter's pattern). See Azoa/AGENTS.md §Settlement gateway.</remarks>
public static class AzoaExchangeAdmissionSettings
{
    public const string AdmitWindowSecondsKey = "AdmitWindowSeconds";
    public const string QuietWindowSecondsKey = "QuietWindowSeconds";
    public const string MaximumClockSkewSecondsKey = "MaximumClockSkewSeconds";
    public const string NodeEnforcesAdmitBeforeKey = "NodeEnforcesAdmitBefore";

    /// <summary>The startup check: parses, then throws unless W &gt; W_admit + skew.</summary>
    public static ExchangeAdmissionPolicy FromConfiguration(IConfiguration configuration)
    {
        var defaults = ExchangeAdmissionPolicy.Default;
        var policy = new ExchangeAdmissionPolicy
        {
            AdmitWindow = ReadSeconds(configuration, AdmitWindowSecondsKey, defaults.AdmitWindow),
            QuietWindow = ReadSeconds(configuration, QuietWindowSecondsKey, defaults.QuietWindow),
            MaximumClockSkew = ReadSeconds(configuration, MaximumClockSkewSecondsKey, defaults.MaximumClockSkew),
            NodeEnforcesAdmitBefore = ReadBoolean(configuration, NodeEnforcesAdmitBeforeKey, defaults.NodeEnforcesAdmitBefore),
        };
        policy.Validate();
        return policy;
    }

    private static TimeSpan ReadSeconds(IConfiguration configuration, string key, TimeSpan fallback)
    {
        var raw = configuration[$"{ExchangeAdmissionPolicy.SectionName}:{key}"];
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;

        return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
            ? TimeSpan.FromSeconds(seconds)
            : throw new InvalidOperationException(
                $"{ExchangeAdmissionPolicy.SectionName}:{key} must be a whole number of seconds; got '{raw}'.");
    }

    private static bool ReadBoolean(IConfiguration configuration, string key, bool fallback)
    {
        var raw = configuration[$"{ExchangeAdmissionPolicy.SectionName}:{key}"];
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;

        return bool.TryParse(raw.Trim(), out var parsed)
            ? parsed
            : throw new InvalidOperationException(
                $"{ExchangeAdmissionPolicy.SectionName}:{key} must be true or false; '{raw}' is neither.");
    }
}

/// <summary>A short, non-reversible fingerprint of the value key, safe to log and to stamp on settlement rows.</summary>
public static class AzoaValueKeyFingerprint
{
    /// <summary>First 12 hex digits of SHA-256 over the key; empty for an unconfigured key.</summary>
    public static string Of(string? valueApiKey)
        => string.IsNullOrWhiteSpace(valueApiKey)
            ? string.Empty
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(valueApiKey.Trim())))[..12].ToLowerInvariant();
}

/// <summary>The running value key's fingerprint; the key itself is not retained.</summary>
public sealed class AzoaValueKeyIdentity : IAzoaValueKeyIdentity
{
    public AzoaValueKeyIdentity(string? valueApiKey)
    {
        Fingerprint = AzoaValueKeyFingerprint.Of(valueApiKey);
    }

    /// <inheritdoc/>
    public string Fingerprint { get; }
}

/// <summary>
/// Boot check for ledger P6-03 (receipts are scoped to the admitting API key): logs the value-key fingerprint, the
/// admission-proof mode and how many open settlements the per-row guard blocks, Critical when any. See Implementations/AGENTS.md §Node proof.
/// </summary>
public sealed class AzoaExchangeProofBootCheck : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ExchangeAdmissionPolicy _admission;
    private readonly string _fingerprint;
    private readonly ILogger<AzoaExchangeProofBootCheck> _logger;

    public AzoaExchangeProofBootCheck(
        IServiceScopeFactory scopeFactory,
        ExchangeAdmissionPolicy admission,
        string fingerprint,
        ILogger<AzoaExchangeProofBootCheck> logger)
    {
        _scopeFactory = scopeFactory;
        _admission = admission;
        _fingerprint = fingerprint;
        _logger = logger;
    }

    /// <summary>The verdict, separate from I/O so it is testable: null when no open row is blocked.</summary>
    public static string? Blocked(string fingerprint, ValueKeyBlockedRows blocked)
        => blocked.Total > 0
            ? $"The AZOA value key now running (fingerprint {fingerprint}) is not the key {blocked.Mismatched} open settlement(s) "
                + $"were stamped under, and {blocked.Unproven} open settlement(s) carry no stamp. Receipts are scoped to the "
                + "admitting key (P6-03), so those settlements are BLOCKED: nothing is sent or read for them. Restore the previous "
                + "key until they complete, then rotate (RUNBOOK: rotating the AZOA value key)."
            : null;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var guard = scope.ServiceProvider.GetRequiredService<ISettlementValueKeyGuard>();
            var blocked = await guard.CountBlockedAsync(stoppingToken);

            _logger.LogInformation(
                "AZOA value key fingerprint {Fingerprint}; {BlockedSettlements} open settlement(s) blocked by key mismatch. "
                + "Exchange admission: Admit-Before = send stamp + {AdmitSeconds}s; a NOT_FOUND "
                + "is proof {ProofSeconds}s after the latest send ONLY when node enforcement is attested: {NodeEnforces}.",
                _fingerprint,
                blocked.Total,
                _admission.AdmitWindow.TotalSeconds,
                _admission.QuietWindow.TotalSeconds,
                _admission.NodeEnforcesAdmitBefore);

            if (Blocked(_fingerprint, blocked) is { } problem)
                _logger.LogCritical("{Problem}", problem);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception failure)
        {
            // A boot log must never take the API down; say that the precondition went unchecked.
            _logger.LogWarning(failure, "The AZOA value-key rotation check (P6-03) could not read open settlements; it was not checked this boot.");
        }
    }
}

/// <summary>Registration: one call registers the validated admission policy, the running key's identity and the P6-03 boot check.</summary>
public static class AzoaExchangeProofRegistration
{
    public const int MinimumKeyLengthToLogFingerprint = 32;

    public static IServiceCollection AddAzoaExchangeProof(
        this IServiceCollection services,
        IConfiguration configuration,
        string valueApiKey)
    {
        var admission = AzoaExchangeAdmissionSettings.FromConfiguration(configuration);
        services.AddSingleton(admission);
        // Registered even with no key (empty fingerprint): a stamped row then reads as a mismatch, never as unguarded.
        var identity = new AzoaValueKeyIdentity(valueApiKey);
        services.AddSingleton<IAzoaValueKeyIdentity>(identity);
        services.AddScoped<ISettlementValueKeyGuard, SettlementValueKeyGuard>();
        services.AddScoped<IPayoutValueKeyGuard, PayoutValueKeyGuard>();

        if (!string.IsNullOrWhiteSpace(valueApiKey))
        {
            // A short dev key could be brute-forced from its digest, so the fingerprint is logged only for a key of real length.
            var loggedFingerprint = valueApiKey.Trim().Length >= MinimumKeyLengthToLogFingerprint
                ? identity.Fingerprint
                : "withheld: key shorter than " + MinimumKeyLengthToLogFingerprint + " characters";
            services.AddHostedService(provider => new AzoaExchangeProofBootCheck(
                provider.GetRequiredService<IServiceScopeFactory>(),
                admission,
                loggedFingerprint,
                provider.GetRequiredService<ILogger<AzoaExchangeProofBootCheck>>()));
        }

        return services;
    }
}
