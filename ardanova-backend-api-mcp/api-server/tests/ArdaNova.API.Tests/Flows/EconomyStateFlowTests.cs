using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using ArdaNova.API.HealthChecks;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Infrastructure;
using ArdaNova.Infrastructure.Azoa;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ArdaNova.API.Tests.Flows;

/// <summary>/health and /ready economy answers with the AZOA node faked at HTTP: the report follows what the node says, not the label.</summary>
public sealed class EconomyStateFlowTests : IAsyncLifetime
{
    private readonly CapturedLogs _logs = new();
    private readonly FakeNode _node = new();
    private readonly SteppingClock _clock = new();
    private WebApplication? _app;
    private HttpClient? _client;
    private ILogger? _startupLogger;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    public static IEnumerable<object?[]> Combinations() =>
    [
        // label, algorandIsNoChain, node network, node chain state, expected economy, expected network, expected mismatch
        ["Simulated", false, NodeNetwork.TestnetLive, NodeChain.Simulated, "simulated", null, false],
        ["Live", false, NodeNetwork.TestnetLive, NodeChain.Live, "testnet", "algorand-testnet", false],
        ["Simulated", false, NodeNetwork.TestnetLive, NodeChain.Live, "testnet", "algorand-testnet", false],
        ["Live", false, NodeNetwork.TestnetLive, NodeChain.Simulated, "simulated", null, true],
        ["Live", false, NodeNetwork.Unreachable, NodeChain.Simulated, "simulated", null, true],
        ["Live", false, NodeNetwork.MainnetLive, NodeChain.Live, "live", "algorand-mainnet", false],
        ["Live", false, NodeNetwork.TestnetWithMainnetOn, NodeChain.Live, "simulated", null, true],
        ["Live", true, NodeNetwork.TestnetLive, NodeChain.Live, "simulated", null, true],
    ];

    [Theory]
    [MemberData(nameof(Combinations))]
    public async Task HealthAndReady_ReportWhatTheNodeSays(
        string label,
        bool algorandIsNoChain,
        NodeNetwork network,
        NodeChain chain,
        string expectedEconomy,
        string? expectedNetwork,
        bool expectedMismatch)
    {
        _node.Network = network;
        _node.Chain = chain;
        await StartAsync(label, algorandIsNoChain);

        var health = await GetJsonAsync("/health");
        health.GetProperty("economy").GetString().Should().Be(expectedEconomy);
        health.GetProperty("network").GetString().Should().Be(expectedNetwork);
        health.GetProperty("mismatch").GetBoolean().Should().Be(expectedMismatch);
        health.GetProperty("status").GetString().Should().Be("healthy");

        var ready = await GetJsonAsync("/ready");
        ready.GetProperty("economy").GetString().Should().Be(expectedEconomy);
        var checkedEconomy = ready.GetProperty("checks").GetProperty("economy");
        checkedEconomy.GetProperty("mode").GetString().Should().Be(expectedEconomy);
        checkedEconomy.GetProperty("mismatch").GetBoolean().Should().Be(expectedMismatch);
        checkedEconomy.GetProperty("reason").GetString().Should().NotBeNullOrWhiteSpace();
        checkedEconomy.GetProperty("nodeReadable").GetBoolean().Should().Be(network != NodeNetwork.Unreachable);
        checkedEconomy.GetProperty("nodeChainProvenLive").GetBoolean().Should().Be(
            network != NodeNetwork.Unreachable && chain == NodeChain.Live);
    }

    public static IEnumerable<object?[]> NodeModeCases() =>
    [
        // label, node blockchainMode field (null = absent), custody says live?, expected economy, expected mismatch, expected nodeBlockchainMode
        ["Live", "simulated", true, "simulated", true, "simulated"],
        ["Simulated", "simulated", true, "simulated", false, "simulated"],
        ["Live", "live", false, "testnet", false, "live"],
        ["Live", "LIVE ", false, "testnet", false, "live"],
        ["Live", "staging", true, "simulated", true, "staging"],
        ["Live", "", true, "simulated", true, ""],
        ["Live", null, true, "testnet", false, null],
        ["Live", null, false, "simulated", true, null],
    ];

    [Theory]
    [MemberData(nameof(NodeModeCases))]
    public async Task TheNodeBlockchainMode_IsTheAuthority_WhenItIsReported(
        string label,
        string? blockchainMode,
        bool custodySaysLive,
        string expectedEconomy,
        bool expectedMismatch,
        string? expectedNodeMode)
    {
        _node.Network = NodeNetwork.TestnetLive;
        _node.Chain = custodySaysLive ? NodeChain.Live : NodeChain.Simulated;
        _node.BlockchainMode = blockchainMode;
        await StartAsync(label, algorandIsNoChain: false);

        var health = await GetJsonAsync("/health");
        health.GetProperty("economy").GetString().Should().Be(expectedEconomy);
        health.GetProperty("mismatch").GetBoolean().Should().Be(expectedMismatch);

        var checkedEconomy = (await GetJsonAsync("/ready")).GetProperty("checks").GetProperty("economy");
        checkedEconomy.GetProperty("nodeBlockchainMode").GetString().Should().Be(expectedNodeMode);
    }

    [Fact]
    public async Task ANonStringBlockchainMode_IsNotProvenLive_EvenWhenCustodySaysLive()
    {
        _node.Network = NodeNetwork.TestnetLive;
        _node.Chain = NodeChain.Live;
        _node.RawBlockchainMode = 1;
        await StartAsync("Live", algorandIsNoChain: false);

        (await GetJsonAsync("/health")).GetProperty("economy").GetString().Should().Be("simulated");
    }

    [Fact]
    public async Task AnObservedTestNetwork_IsRefusedInProduction_ButNotElsewhere()
    {
        _node.Network = NodeNetwork.TestnetLive;
        _node.Chain = NodeChain.Live;
        _node.BlockchainMode = "live";
        await StartAsync("Live", algorandIsNoChain: false);
        var state = await _app!.Services.GetRequiredService<EconomyStateProvider>()
            .GetAsync(ConfiguredReport("Live", algorandIsNoChain: false));
        state.Economy.Should().Be("testnet");

        var refuse = () => EconomyStateResolution.ThrowIfTestNetworkInProduction(state, isProduction: true);
        refuse.Should().Throw<InvalidOperationException>().WithMessage("*test-network*");
        EconomyStateResolution.ThrowIfTestNetworkInProduction(state, isProduction: false);
    }

    [Fact]
    public async Task ALiveMainnet_IsNotRefusedInProduction()
    {
        _node.Network = NodeNetwork.MainnetLive;
        _node.Chain = NodeChain.Live;
        _node.BlockchainMode = "live";
        await StartAsync("Live", algorandIsNoChain: false);
        var state = await _app!.Services.GetRequiredService<EconomyStateProvider>()
            .GetAsync(ConfiguredReport("Live", algorandIsNoChain: false));

        state.Economy.Should().Be("live");
        EconomyStateResolution.ThrowIfTestNetworkInProduction(state, isProduction: true);
    }

    [Fact]
    public async Task ALiveLabelTheNodeCannotBack_IsLoggedCriticalAtStartup_AndStillServes()
    {
        _node.Network = NodeNetwork.TestnetLive;
        _node.Chain = NodeChain.Simulated;
        await StartAsync("Live", algorandIsNoChain: false);

        var state = await _app!.Services.GetRequiredService<EconomyStateProvider>()
            .GetAsync(ConfiguredReport("Live", algorandIsNoChain: false));
        EconomyModeHealthCheck.LogStartupObservation(_startupLogger!, state);

        _logs.Lines.Should().Contain(line => line.StartsWith("Critical") && line.Contains("ECONOMY MISMATCH"));
        (await GetJsonAsync("/health")).GetProperty("economy").GetString().Should().Be("simulated");
    }

    [Fact]
    public async Task AMismatch_IsLoggedOncePerChange_NotPerRequest()
    {
        _node.Network = NodeNetwork.TestnetLive;
        _node.Chain = NodeChain.Simulated;
        await StartAsync("Live", algorandIsNoChain: false);

        for (var request = 0; request < 3; request++)
            await GetJsonAsync("/health");
        _logs.Lines.Count(line => line.StartsWith("Warning") && line.Contains("with a mismatch")).Should().Be(1);

        // The node recovers: the cache expires, the state changes, and the change is logged (not as a warning).
        _node.Chain = NodeChain.Live;
        _clock.Advance(EconomyStateProvider.CacheFor + TimeSpan.FromSeconds(1));
        (await GetJsonAsync("/health")).GetProperty("economy").GetString().Should().Be("testnet");
        _logs.Lines.Should().Contain(line => line.StartsWith("Information") && line.Contains("Economy state testnet"));
        _logs.Lines.Count(line => line.StartsWith("Warning")).Should().Be(1);
    }

    [Fact]
    public async Task TheNodeIsReadOncePerCacheWindow_NotOncePerRequest()
    {
        _node.Network = NodeNetwork.TestnetLive;
        _node.Chain = NodeChain.Live;
        await StartAsync("Live", algorandIsNoChain: false);

        for (var request = 0; request < 5; request++)
            await GetJsonAsync("/health");

        _node.NetworkReads.Should().Be(1);
    }

    private static EconomyModeReport ConfiguredReport(string label, bool algorandIsNoChain)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(Settings(label, algorandIsNoChain)).Build();
        var settings = configuration.GetSection(AzoaSettings.SectionName).Get<AzoaSettings>()!;
        return EconomyModeResolution.Resolve(settings, algorandIsNoChain ? "Simulated" : "Azoa", algorandIsNoChain);
    }

    private static Dictionary<string, string?> Settings(string label, bool algorandIsNoChain) => new()
    {
        ["Azoa:Mode"] = label,
        ["Azoa:BaseUrl"] = "http://node.test",
        ["Azoa:EnableCustodialAccounts"] = "true",
        ["Algorand:Provider"] = algorandIsNoChain ? "Simulated" : "Azoa",
    };

    private async Task StartAsync(string label, bool algorandIsNoChain)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Information);
        builder.Logging.AddProvider(_logs);
        builder.Configuration.AddInMemoryCollection(Settings(label, algorandIsNoChain));

        var azoa = builder.Configuration.GetSection(AzoaSettings.SectionName).Get<AzoaSettings>()!;
        builder.Services.Configure<AzoaSettings>(builder.Configuration.GetSection(AzoaSettings.SectionName));
        builder.Services.AddSingleton<TimeProvider>(_clock);
        DependencyInjection.AddEconomyStateObservation(builder.Services, azoa);
        builder.Services.AddHttpClient(EconomyStateProvider.NetworkProbeClientName)
            .ConfigurePrimaryHttpMessageHandler(() => _node);
        builder.Services.AddHttpClient<IAzoaCustodialNodeClient, AzoaCustodialNodeClient>(
                client => client.BaseAddress = new Uri("http://node.test"))
            .ConfigurePrimaryHttpMessageHandler(() => _node);
        builder.Services.AddScoped<IAzoaCustodialAccountGateway, AzoaCustodialAccountGateway>();

        var capabilities = new AlgorandProviderCapabilities(
            algorandIsNoChain ? "Simulated" : "Azoa", algorandIsNoChain, false);
        _app = builder.Build();
        _app.MapHealth(capabilities);
        // /ready's economy section is the real projection; the rest of /ready (database, schema) is not under test here.
        _app.MapGet("/ready", async (IConfiguration configuration, EconomyStateProvider provider, CancellationToken ct) =>
        {
            var economy = await provider.GetAsync(EconomyModeHealthCheck.Resolve(configuration, capabilities), ct);
            return Results.Json(new { economy = economy.Economy, checks = new { economy = EconomyModeHealthCheck.Describe(economy) } });
        });
        await _app.StartAsync();
        _startupLogger = _app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
        _client = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    private async Task<JsonElement> GetJsonAsync(string path)
    {
        using var response = await _client!.GetAsync(path);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    public enum NodeNetwork { TestnetLive, MainnetLive, TestnetWithMainnetOn, Unreachable }

    public enum NodeChain { Simulated, Live }

    /// <summary>The AZOA node at the process edge: GET /api/network and the tenant custody capabilities, shaped like the node's envelope.</summary>
    private sealed class FakeNode : HttpMessageHandler
    {
        private int _networkReads;
        public NodeNetwork Network { get; set; }
        public NodeChain Chain { get; set; }
        /// <summary>The blockchainMode word the node sends; null leaves the field out, as an older node does.</summary>
        public string? BlockchainMode { get; set; }
        /// <summary>A non-string blockchainMode value, sent as-is when set.</summary>
        public object? RawBlockchainMode { get; set; }
        public int NetworkReads => _networkReads;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/network")
            {
                Interlocked.Increment(ref _networkReads);
                if (Network == NodeNetwork.Unreachable)
                    throw new HttpRequestException("connection refused");

                var (defaultNetwork, mainnet) = Network switch
                {
                    NodeNetwork.MainnetLive => ("mainnet", true),
                    NodeNetwork.TestnetWithMainnetOn => ("testnet", true),
                    _ => ("testnet", false),
                };
                var result = new Dictionary<string, object?>
                {
                    ["defaultNetwork"] = defaultNetwork,
                    ["networks"] = new
                    {
                        devnet = new { algorand = new { isEnabled = true } },
                        testnet = new { algorand = new { isEnabled = true } },
                        mainnet = new { algorand = new { isEnabled = mainnet } },
                    },
                };
                if (RawBlockchainMode is not null)
                    result["blockchainMode"] = RawBlockchainMode;
                else if (BlockchainMode is not null)
                    result["blockchainMode"] = BlockchainMode;
                return Task.FromResult(Json(new { result, message = "Network configuration." }));
            }

            if (path == "/api/tenant/custodial-accounts/capabilities")
            {
                // AZOA's CustodyModeResolver: Platform custody is available only when Blockchain:Mode is not Simulated.
                var live = Chain == NodeChain.Live;
                return Task.FromResult(Json(new
                {
                    result = new
                    {
                        enabled = true,
                        walletChain = "Algorand",
                        custodyMode = live ? "Platform" : "Disabled",
                        custodyAvailable = live,
                    },
                    message = "ok",
                }));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };
    }

    private sealed class SteppingClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class CapturedLogs : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _lines = new();
        public IReadOnlyCollection<string> Lines => _lines.ToArray();
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(_lines);
        public void Dispose() { }

        private sealed class CapturingLogger(ConcurrentQueue<string> sink) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => sink.Enqueue($"{logLevel} {formatter(state, exception)}");
        }
    }
}
