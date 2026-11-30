namespace ArdaNova.Infrastructure.Algorand;

/// <summary>
/// Configuration settings for the Algorand blockchain integration.
/// Bound from appsettings.json "Algorand" section and/or environment variables.
/// </summary>
public class AlgorandSettings
{
    public const string SectionName = "Algorand";

    /// <summary>Explicitly requires the selected provider to support address-based credential operations.</summary>
    public bool RequireCredentialOperations { get; set; }

    /// <summary>
    /// Algorand network: "testnet", "mainnet", or "betanet"
    /// </summary>
    public string Network { get; set; } = "testnet";

    /// <summary>
    /// Algod node API URL
    /// </summary>
    public string NodeUrl { get; set; } = "https://testnet-api.algonode.cloud";

    /// <summary>
    /// Algorand Indexer API URL
    /// </summary>
    public string IndexerUrl { get; set; } = "https://testnet-idx.algonode.cloud";

    /// <summary>
    /// Platform account Algorand address (read by CredentialUtilityService).
    /// </summary>
    public string PlatformAddress { get; set; } = string.Empty;

    /// <summary>
    /// Optional Algod API token (not required for AlgoNode public endpoints)
    /// </summary>
    public string AlgodToken { get; set; } = string.Empty;

    /// <summary>
    /// Optional Indexer API token (not required for AlgoNode public endpoints)
    /// </summary>
    public string IndexerToken { get; set; } = string.Empty;
}
