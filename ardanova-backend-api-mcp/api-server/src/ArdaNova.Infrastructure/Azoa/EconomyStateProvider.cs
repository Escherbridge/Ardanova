namespace ArdaNova.Infrastructure.Azoa;

using System.Text.Json;
using ArdaNova.Application.Services.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Reads the node's public network state plus its custody capabilities and resolves the economy state.
/// Cached and time-boxed; see Azoa/AGENTS.md §Economy state.
/// </summary>
public sealed class EconomyStateProvider
{
    public const string NetworkProbeClientName = "azoa-network-probe";

    public static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan ReadBudget = TimeSpan.FromSeconds(2.5);
    private const int MaximumResponseBytes = 256 * 1024;

    private readonly IHttpClientFactory _httpClients;
    private readonly IServiceScopeFactory _scopes;
    private readonly AzoaSettings _settings;
    private readonly ILogger<EconomyStateProvider> _logger;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _singleFlight = new(1, 1);
    private readonly object _gate = new();
    private NodeChainObservation? _observation;
    private DateTimeOffset _observedAt;
    private string? _lastLoggedSignature;

    public EconomyStateProvider(
        IHttpClientFactory httpClients,
        IServiceScopeFactory scopes,
        IOptions<AzoaSettings> settings,
        ILogger<EconomyStateProvider> logger,
        TimeProvider clock)
    {
        _httpClients = httpClients;
        _scopes = scopes;
        _settings = settings.Value;
        _logger = logger;
        _clock = clock;
    }

    /// <summary>The truthful economy state for the given configured report; reads the node at most once per cache window.</summary>
    public async Task<EconomyStateReport> GetAsync(EconomyModeReport configured, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(configured);

        // A deployment with every value rail off never needs the node to say it is not real.
        var observed = configured.Mode == EconomyMode.Disabled
            ? NodeChainObservation.Unreadable("no value rail is switched on")
            : await ObserveCachedAsync(ct);
        var report = EconomyStateResolution.Resolve(configured, observed);
        LogOnChange(report);
        return report;
    }

    private async Task<NodeChainObservation> ObserveCachedAsync(CancellationToken ct)
    {
        if (TryGetFresh(out var cached))
            return cached;

        await _singleFlight.WaitAsync(ct);
        try
        {
            if (TryGetFresh(out cached))
                return cached;

            var observed = await ObserveAsync();
            lock (_gate)
            {
                _observation = observed;
                _observedAt = _clock.GetUtcNow();
            }

            return observed;
        }
        finally
        {
            _singleFlight.Release();
        }
    }

    private bool TryGetFresh(out NodeChainObservation observation)
    {
        lock (_gate)
        {
            observation = _observation!;
            return _observation is not null && _clock.GetUtcNow() - _observedAt < CacheFor;
        }
    }

    // The budget is its own token: a cancelled request must not cache a false "unreadable" for everyone.
    private async Task<NodeChainObservation> ObserveAsync()
    {
        using var budget = new CancellationTokenSource(ReadBudget);
        try
        {
            var network = await ReadNetworkAsync(budget.Token);
            if (!network.Readable)
                return network;

            // The node's own blockchainMode is the authority when present; custody inference only covers an older node without it.
            var proven = NodeChainObservation.ProofFromBlockchainMode(network.BlockchainMode)
                ?? await ReadChainProvenLiveAsync(budget.Token);
            return network with
            {
                ChainProvenLive = proven,
                Detail = proven ? null : DescribeUnproven(network.BlockchainMode),
            };
        }
        catch (Exception)
        {
            // Deny by default: any failure to read is "cannot prove live".
            return NodeChainObservation.Unreadable("the read failed or timed out");
        }
    }

    private static string DescribeUnproven(string? blockchainMode) => blockchainMode switch
    {
        null => "the node does not state whether its chain is simulated or live",
        NodeChainObservation.SimulatedBlockchainMode => "the node reports its chain as simulated",
        _ => "the node reports an unrecognised blockchainMode",
    };

    // The node's public GET /api/network: default network, per-network enablement and (newer nodes) blockchainMode.
    private async Task<NodeChainObservation> ReadNetworkAsync(CancellationToken ct)
    {
        if (!Uri.TryCreate(_settings.BaseUrl, UriKind.Absolute, out _))
            return NodeChainObservation.Unreadable("no AZOA node address is configured");

        var http = _httpClients.CreateClient(NetworkProbeClientName);
        using var response = await http.GetAsync("/api/network", HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            return NodeChainObservation.Unreadable($"the network read answered {(int)response.StatusCode}");

        await response.Content.LoadIntoBufferAsync(MaximumResponseBytes, ct);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        if (!TryGetProperty(document.RootElement, "result", out var result)
            || !TryGetProperty(result, "defaultNetwork", out var defaultNetworkElement)
            || defaultNetworkElement.ValueKind != JsonValueKind.String
            || !TryGetProperty(result, "networks", out var networks))
        {
            return NodeChainObservation.Unreadable("the network read had an unexpected shape");
        }

        var defaultNetwork = defaultNetworkElement.GetString()!.Trim().ToLowerInvariant();
        // Absent or null = an older node. Present but not a string is unrecognised, not absent.
        string? blockchainMode = null;
        if (TryGetProperty(result, "blockchainMode", out var modeElement) && modeElement.ValueKind != JsonValueKind.Null)
        {
            blockchainMode = modeElement.ValueKind == JsonValueKind.String
                ? modeElement.GetString()!.Trim().ToLowerInvariant()
                : "(not a string)";
        }

        return new NodeChainObservation(
            Readable: true,
            DefaultNetwork: defaultNetwork,
            DefaultNetworkEnabled: ChainEnabled(networks, defaultNetwork) == true,
            MainnetEnabled: ChainEnabled(networks, "mainnet"),
            ChainProvenLive: false,
            Detail: null,
            BlockchainMode: blockchainMode);
    }

    // The tenant capabilities say Platform custody is available only on a non-simulated node (AZOA CustodyModeResolver).
    private async Task<bool> ReadChainProvenLiveAsync(CancellationToken ct)
    {
        if (!_settings.EnableCustodialAccounts)
            return false;

        using var scope = _scopes.CreateScope();
        var gateway = scope.ServiceProvider.GetRequiredService<IAzoaCustodialAccountGateway>();
        var capabilities = await gateway.GetCapabilitiesAsync(ct);
        return capabilities.IsSuccess
            && capabilities.Value is { CustodyAvailable: true, CustodyMode: var mode }
            && (mode.Equals("Platform", StringComparison.OrdinalIgnoreCase)
                || mode.Equals("Node", StringComparison.OrdinalIgnoreCase));
    }

    private static bool? ChainEnabled(JsonElement networks, string network)
    {
        if (!TryGetProperty(networks, network, out var entry)
            || !TryGetProperty(entry, "algorand", out var chain)
            || !TryGetProperty(chain, "isEnabled", out var enabled))
        {
            return null;
        }

        return enabled.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        value = default;
        if (element.ValueKind != JsonValueKind.Object)
            return false;

        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        return false;
    }

    // Once per change, never per request.
    private void LogOnChange(EconomyStateReport report)
    {
        var signature = $"{report.Economy}|{report.Mismatch}|{report.Reason}";
        lock (_gate)
        {
            if (signature == _lastLoggedSignature)
                return;
            _lastLoggedSignature = signature;
        }

        if (report.Mismatch)
            _logger.LogWarning("Economy state {Economy} with a mismatch: {Reason}", report.Economy, report.Reason);
        else
            _logger.LogInformation("Economy state {Economy}: {Reason}", report.Economy, report.Reason);
    }
}
