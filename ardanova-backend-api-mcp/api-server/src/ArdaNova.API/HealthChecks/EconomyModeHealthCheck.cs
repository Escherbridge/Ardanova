namespace ArdaNova.API.HealthChecks;

using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Infrastructure.Azoa;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

/// <summary>
/// The API host's view of the economy mode: the /health and /ready projection, and the startup
/// banner's log level. The mode itself, its reason and the banner text come from
/// <see cref="EconomyModeResolution"/> in ArdaNova.Infrastructure, so the MCP host -- which boots
/// the same AZOA settings through AddInfrastructure -- reports the same words from the same code.
/// </summary>
public static class EconomyModeHealthCheck
{
    /// <summary>
    /// Resolves the mode from the container's registered capabilities. This is authoritative:
    /// <see cref="EconomyModeResolution.ResolveFromConfiguration"/> maps provider names to chain
    /// reality on its own, and Program.cs re-runs the Production refusal against this result so
    /// a drift between the two fails closed at startup instead of shipping a wrong banner.
    /// </summary>
    public static EconomyModeReport Resolve(
        IConfiguration configuration,
        AlgorandProviderCapabilities algorandCapabilities)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(algorandCapabilities);

        var settings = configuration.GetSection(AzoaSettings.SectionName).Get<AzoaSettings>()
            ?? new AzoaSettings();
        return EconomyModeResolution.Resolve(
            settings,
            algorandCapabilities.Provider,
            algorandCapabilities.IsNoChain,
            configuration.GetValue<bool>($"{ArdaOnRampOptions.SectionName}:Enabled"));
    }

    /// <summary>The /health body: additive over the original shape; `economy` may now be "testnet" and `network` names the chain when known.</summary>
    public static object HealthBody(EconomyStateReport state)
    {
        ArgumentNullException.ThrowIfNull(state);

        return new
        {
            status = "healthy",
            timestamp = DateTime.UtcNow,
            service = "ardanova-api",
            // "live" | "testnet" | "simulated" | "disabled": derived from what the node reports, never from the label alone.
            economy = state.Economy,
            network = state.Network,
            mismatch = state.Mismatch,
        };
    }

    /// <summary>Maps the anonymous /health probe; a healthy API process is not evidence of a working economy.</summary>
    public static void MapHealth(this IEndpointRouteBuilder app, AlgorandProviderCapabilities algorandCapabilities)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/health", async (
            IConfiguration configuration,
            EconomyStateProvider provider,
            CancellationToken cancellationToken) =>
            Results.Ok(HealthBody(await provider.GetAsync(Resolve(configuration, algorandCapabilities), cancellationToken))))
            .AllowAnonymous();
    }

    /// <summary>The /ready projection: the derived state, what the node reported, and the settings compared to it.</summary>
    public static object Describe(EconomyStateReport state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var report = state.Configured;
        return new
        {
            mode = state.Economy,
            network = state.Network,
            mismatch = state.Mismatch,
            reason = state.Reason,
            nodeReadable = state.Observed.Readable,
            nodeDefaultNetwork = state.Observed.DefaultNetwork,
            nodeDefaultNetworkEnabled = state.Observed.DefaultNetworkEnabled,
            nodeMainnetEnabled = state.Observed.MainnetEnabled,
            nodeChainProvenLive = state.Observed.ChainProvenLive,
            nodeBlockchainMode = state.Observed.BlockchainMode,
            azoaMode = report.AzoaMode,
            algorandProvider = report.AlgorandProvider,
            // Deprecated names kept for one release; both now say what was OBSERVED (true only for a live mainnet chain).
            nodeValueMovesAreReal = state.ObservedValueIsReal,
            chainValueMovesAreReal = state.ObservedValueIsReal,
            partiallyReal = state.IsPartiallyReal,
            fundingCheckoutEnabled = report.FundingCheckoutEnabled,
            settlementOutboxEnabled = report.SettlementOutboxEnabled,
            custodialAccountsEnabled = report.CustodialAccountsEnabled,
            addFundsEnabled = report.AddFundsEnabled,
            liveWithNoWayIn = state.State == EconomyState.Live && !report.AddFundsEnabled,
        };
    }

    /// <summary>
    /// Startup guard rail: a configuration that claims Live while the node cannot prove a live chain is
    /// logged Critical and keeps reporting simulated; it never crashes the service.
    /// </summary>
    public static void LogStartupObservation(ILogger logger, EconomyStateReport state)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(state);

        if (state.ConfiguredRealButReportedSimulated)
        {
            logger.LogCritical(
                "ECONOMY MISMATCH: Azoa:Mode={AzoaMode} claims real value but the AZOA node does not prove it; reporting simulated. {Reason}",
                state.Configured.AzoaMode,
                state.Reason);
        }
        else
        {
            logger.LogInformation("Economy observed as {Economy}: {Reason}", state.Economy, state.Reason);
        }
    }

    /// <summary>
    /// Writes the startup banner. A non-live economy is never an Information line, so a simulated
    /// stack cannot scroll past unnoticed in a deploy log.
    /// </summary>
    public static void LogStartupBanner(ILogger logger, EconomyModeReport report, bool isProduction)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(report);

        var banner = EconomyModeResolution.DescribeBanner(report);

        if (report.Mode == EconomyMode.Live)
            logger.LogInformation("{EconomyBanner}", banner);
        else if (isProduction)
            logger.LogCritical("{EconomyBanner}", banner);
        else
            logger.LogWarning("{EconomyBanner}", banner);
    }
}
