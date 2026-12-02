namespace ArdaNova.Infrastructure.Azoa;

using ArdaNova.Application.Services.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

/// <summary>
/// Practice-economy answer for the verification re-check (Azoa/AGENTS.md section Verification provenance): the same
/// observation /health reports, read through <see cref="EconomyStateProvider"/>.
/// </summary>
public sealed class EconomyStateVerificationPosture(
    EconomyStateProvider provider,
    IOptions<AzoaSettings> settings,
    IConfiguration configuration,
    AlgorandProviderCapabilities capabilities) : IAzoaVerificationPosture
{
    public async Task<bool> IsPracticeEconomyAsync(CancellationToken ct = default)
    {
        var configured = EconomyModeResolution.Resolve(
            settings.Value,
            capabilities.Provider,
            capabilities.IsNoChain,
            configuration.GetValue<bool>($"{ArdaOnRampOptions.SectionName}:Enabled"));
        return IsPractice(await provider.GetAsync(configured, ct));
    }

    /// <summary>
    /// Practice only when no value rail is on, or the node was read and says its chain is simulated (or says nothing and is
    /// not proven live). Unreadable, a live or test-network chain, and an unrecognised blockchainMode are all NOT practice.
    /// </summary>
    public static bool IsPractice(EconomyStateReport state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.State == EconomyState.Disabled)
            return true;
        var observed = state.Observed;
        return observed.Readable
            && !observed.ChainProvenLive
            && observed.BlockchainMode is null or NodeChainObservation.SimulatedBlockchainMode;
    }
}
