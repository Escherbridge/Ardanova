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
    /// Practice only when the node was read, ArdaNova's own settings do not claim real value (<c>Azoa:Mode</c> is not Live), the economy is
    /// not Disabled, and the node's own words say nothing here is real money: <c>blockchainMode</c> exactly "simulated" (and not proven
    /// live), OR exactly "live" on <c>defaultNetwork</c> devnet/testnet with mainnet not enabled (the real Algorand testnet, tokens
    /// without value). Mainnet, a missing or unrecognised network or mode, and an unreadable node are NOT practice (fail closed), so an
    /// attested verdict can never pass on mainnet. Disabled is false on purpose: it only says no rail is switched on, it does not prove
    /// cash-out, payout or on-ramp switches are off. <c>Algorand:Provider=Azoa</c> is delegation, not a claim, so it is not read.
    /// </summary>
    public static bool IsPractice(EconomyStateReport state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var observed = state.Observed;
        if (state.State == EconomyState.Disabled || !observed.Readable || state.Configured.NodeValueMovesAreReal)
            return false;

        return observed.BlockchainMode switch
        {
            NodeChainObservation.SimulatedBlockchainMode => !observed.ChainProvenLive,
            NodeChainObservation.LiveBlockchainMode => observed.ChainProvenLive
                && observed.DefaultNetwork is "devnet" or "testnet"
                && observed.MainnetEnabled != true,
            _ => false,
        };
    }
}
