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
    /// Practice only when ALL hold: the node was read, it states <c>blockchainMode</c> as exactly "simulated", it is not proven live, and
    /// ArdaNova's own settings do not claim real value (<c>Azoa:Mode</c> is not Live). A missing or unrecognised mode, an unreadable node,
    /// a test network, a live chain and a Disabled economy are NOT practice. Disabled is false on purpose: it only says no rail is
    /// switched on, it does not prove cash-out, payout or on-ramp switches are off, and with custody off no member status can be read
    /// anyway, so the attested rule is never reached there. ArdaNova holds no Stripe credentials, so the fiat rails are the node's own
    /// (its posture is the <c>blockchainMode</c> read above); <c>Algorand:Provider=Azoa</c> is delegation, not a claim, so it is not read.
    /// </summary>
    public static bool IsPractice(EconomyStateReport state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var observed = state.Observed;
        return state.State != EconomyState.Disabled
            && observed.Readable
            && observed.BlockchainMode == NodeChainObservation.SimulatedBlockchainMode
            && !observed.ChainProvenLive
            && !state.Configured.NodeValueMovesAreReal;
    }
}
