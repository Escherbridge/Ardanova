namespace ArdaNova.Infrastructure.Azoa;

/// <summary>What the product may truthfully tell a person about the value in it. See Azoa/AGENTS.md §Economy state.</summary>
public enum EconomyState
{
    /// <summary>No value rail is switched on.</summary>
    Disabled,

    /// <summary>Nothing here has real value, or this host cannot prove otherwise.</summary>
    Simulated,

    /// <summary>The node reports a live chain on a test network with mainnet off; tokens have no real value (practice on the real testnet).</summary>
    Testnet,

    /// <summary>The node reports a live chain on an enabled mainnet and ArdaNova is configured for it.</summary>
    Live,
}

/// <summary>
/// What the AZOA node REPORTED, read once and cached. Every field is deny-by-default: anything the node
/// did not state is false/null, never assumed.
/// </summary>
/// <param name="Readable">The node answered its public network read with a usable body.</param>
/// <param name="DefaultNetwork">The node's default network, lower-cased ("devnet", "testnet", "mainnet").</param>
/// <param name="DefaultNetworkEnabled">The node's chain is enabled on its default network.</param>
/// <param name="MainnetEnabled">The node's chain is enabled on mainnet; null when the node did not say.</param>
/// <param name="ChainProvenLive">The node's custody capabilities prove its chain is not simulated.</param>
/// <param name="Detail">One plain sentence on what could not be observed, or null.</param>
/// <param name="BlockchainMode">The node's own blockchainMode word, trimmed and lower-cased; null when the node did not send the field (an older node).</param>
public sealed record NodeChainObservation(
    bool Readable,
    string? DefaultNetwork,
    bool DefaultNetworkEnabled,
    bool? MainnetEnabled,
    bool ChainProvenLive,
    string? Detail,
    string? BlockchainMode = null)
{
    public const string SimulatedBlockchainMode = "simulated";
    public const string LiveBlockchainMode = "live";

    public static NodeChainObservation Unreadable(string detail) => new(false, null, false, null, false, detail);

    /// <summary>
    /// What the node's blockchainMode proves about its chain: null when the node did not state one (caller falls back to custody
    /// inference); true only for exactly "live"; false for "simulated" and for any unrecognised word (deny by default).
    /// </summary>
    public static bool? ProofFromBlockchainMode(string? blockchainMode) => blockchainMode switch
    {
        null => null,
        LiveBlockchainMode => true,
        _ => false,
    };

    /// <summary>The kind of chain the node's own report supports, independent of ArdaNova's settings.</summary>
    public ObservedChain Chain
    {
        get
        {
            if (!Readable || !ChainProvenLive || !DefaultNetworkEnabled || MainnetEnabled is null)
                return ObservedChain.NotProvenLive;

            return DefaultNetwork switch
            {
                "devnet" or "testnet" when MainnetEnabled == false => ObservedChain.TestNetwork,
                "mainnet" when MainnetEnabled == true => ObservedChain.Mainnet,
                _ => ObservedChain.Inconsistent,
            };
        }
    }
}

public enum ObservedChain
{
    /// <summary>Unreadable, simulated, or the node did not prove otherwise.</summary>
    NotProvenLive,

    /// <summary>Live chain, test network default, mainnet off.</summary>
    TestNetwork,

    /// <summary>Live chain, mainnet default and enabled.</summary>
    Mainnet,

    /// <summary>Live chain but the network flags contradict each other (e.g. testnet default with mainnet on).</summary>
    Inconsistent,
}

/// <summary>The derived, truthful economy state plus the evidence behind it.</summary>
public sealed record EconomyStateReport(
    EconomyState State,
    string? Network,
    bool Mismatch,
    string Reason,
    EconomyModeReport Configured,
    NodeChainObservation Observed)
{
    /// <summary>Wire word for /health and /ready: "disabled", "simulated", "testnet" or "live".</summary>
    public string Economy => State switch
    {
        EconomyState.Live => "live",
        EconomyState.Testnet => "testnet",
        EconomyState.Simulated => "simulated",
        _ => "disabled",
    };

    /// <summary>The configuration says real value but the report is simulated: the guard-rail condition.</summary>
    public bool ConfiguredRealButReportedSimulated =>
        Configured.NodeValueMovesAreReal && State == EconomyState.Simulated;

    /// <summary>Observed: the node's chain is the live mainnet, whatever ArdaNova says.</summary>
    public bool ObservedValueIsReal => Observed.Chain == ObservedChain.Mainnet;

    /// <summary>A real leg exists on the node that this report does not call live.</summary>
    public bool IsPartiallyReal => ObservedValueIsReal && State != EconomyState.Live;
}

/// <summary>Derives <see cref="EconomyStateReport"/> from ArdaNova's settings and the node's report; the safer state always wins.</summary>
public static class EconomyStateResolution
{
    /// <summary>
    /// Production guard on the OBSERVED state: a test network is not "live" however the config is labelled. Config-only
    /// ThrowIfNotLiveInProduction cannot see this; an unreadable or simulated node is reported, never thrown on (boot must not depend on the node being up).
    /// </summary>
    public static void ThrowIfTestNetworkInProduction(EconomyStateReport report, bool isProduction)
    {
        ArgumentNullException.ThrowIfNull(report);

        // Only a deployment that CLAIMS real value (Azoa:Mode=Live) is refused on a test network; a practice deployment on testnet is intended.
        if (isProduction && report.State == EconomyState.Testnet && report.Configured.NodeValueMovesAreReal)
            throw new InvalidOperationException(
                $"Production refuses a test-network economy: the AZOA node reports a live chain on {report.Observed.DefaultNetwork} "
                + "with mainnet off, so tokens have no real value. Point Azoa:BaseUrl at a mainnet node, or run this host outside Production.");
    }

    public static EconomyStateReport Resolve(EconomyModeReport configured, NodeChainObservation observed)
    {
        ArgumentNullException.ThrowIfNull(configured);
        ArgumentNullException.ThrowIfNull(observed);

        if (configured.Mode == EconomyMode.Disabled)
            return new(EconomyState.Disabled, null, false, configured.Reason, configured, observed);

        // Azoa:Mode=Live is the only label that claims real value; Algorand:Provider=Azoa alone means "delegate to the node".
        var labelClaimsReal = configured.NodeValueMovesAreReal;
        var settingsAgreeReal = configured.NodeValueMovesAreReal && configured.ChainValueMovesAreReal;

        // Resolved by what the node reports; the label can only ever pull the answer towards simulated.
        var chain = observed.Chain;
        if (chain == ObservedChain.NotProvenLive)
        {
            var reason = !observed.Readable
                ? $"Practice mode: the AZOA node could not be read ({observed.Detail})."
                : labelClaimsReal
                    ? $"Azoa:Mode says Live but the node does not prove a live chain ({observed.Detail ?? "no live chain reported"}); reporting simulated."
                    : $"The node does not prove a live chain ({observed.Detail ?? "no live chain reported"}); nothing here has real value.";
            return new(EconomyState.Simulated, null, labelClaimsReal, reason, configured, observed);
        }

        if (chain == ObservedChain.Inconsistent)
        {
            var reason = $"The node reports a live chain with contradictory networks (default {observed.DefaultNetwork}, mainnet enabled {observed.MainnetEnabled}); reporting simulated.";
            return new(EconomyState.Simulated, null, true, reason, configured, observed);
        }

        // Practice on a real test network (owner decision 2026-12-02): the node is live on devnet/testnet, mainnet is off, and ArdaNova does not
        // claim real value. Not a mismatch; the verification posture agrees (EconomyStateVerificationPosture.IsPractice).
        if (chain == ObservedChain.TestNetwork && !labelClaimsReal)
        {
            return new(
                EconomyState.Testnet,
                $"algorand-{observed.DefaultNetwork}",
                false,
                $"Practice mode on the AZOA node's live {observed.DefaultNetwork} test network with mainnet off; tokens have no real value.",
                configured,
                observed);
        }

        if (!settingsAgreeReal)
        {
            var reason = $"The node reports a live chain on {observed.DefaultNetwork} but ArdaNova is configured simulated "
                + $"(Azoa:Mode={configured.AzoaMode}, Algorand:Provider={configured.AlgorandProvider}); reporting simulated.";
            return new(EconomyState.Simulated, null, true, reason, configured, observed);
        }

        return chain == ObservedChain.TestNetwork
            ? new(
                EconomyState.Testnet,
                $"algorand-{observed.DefaultNetwork}",
                false,
                $"The node reports a live chain on the {observed.DefaultNetwork} test network with mainnet off and ArdaNova agrees; tokens have no real value.",
                configured,
                observed)
            : new(
                EconomyState.Live,
                "algorand-mainnet",
                false,
                "The node reports a live chain on mainnet and ArdaNova is configured for it: value operations move real funds.",
                configured,
                observed);
    }
}
