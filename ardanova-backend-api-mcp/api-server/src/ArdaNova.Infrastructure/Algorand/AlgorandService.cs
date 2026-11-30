namespace ArdaNova.Infrastructure.Algorand;

using System.Text.Json;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Quarantined Legacy provider: read-only Algorand queries; every value operation fails fast
/// (see AGENTS.md section "Legacy provider quarantine").
/// </summary>
public class AlgorandService : IAlgorandService
{
    /// <summary>The refusal returned by every value operation on this provider.</summary>
    public const string DirectSignerNotImplementedMessage =
        "Algorand:Provider=Legacy cannot sign or submit transactions: the direct platform-mnemonic "
        + "signer is not implemented. Chain operations go through the AZOA node (Algorand:Provider=Azoa).";

    private readonly AlgorandSettings _settings;
    private readonly HttpClient _httpClient;
    private readonly ILogger<AlgorandService> _logger;

    public AlgorandService(
        IOptions<AlgorandSettings> settings,
        HttpClient httpClient,
        ILogger<AlgorandService> logger)
    {
        _settings = settings.Value;
        _httpClient = httpClient;
        _logger = logger;
    }

    private static bool TryParseAssetId(string assetId, out ulong result)
        => ulong.TryParse(assetId, out result);

    private static Task<Result<T>> Refuse<T>() => Task.FromResult(Result<T>.Failure(DirectSignerNotImplementedMessage));


    // ========================================================================
    // BuildARC19MetadataAsync
    // ========================================================================

    /// <inheritdoc/>
    public Task<Result<string>> BuildARC19MetadataAsync(
        CredentialMetadataInput credential,
        CancellationToken ct = default)
    {
        try
        {
            var scopeLabel = credential.Scope.Equals("GUILD", StringComparison.OrdinalIgnoreCase)
                ? "guild"
                : "project";

            var metadata = new
            {
                standard = "arc19",
                name = "ArdaNova Membership Credential",
                description = $"Soulbound governance credential for {credential.ScopeName}",
                properties = new
                {
                    credentialId = credential.CredentialId,
                    scope = credential.Scope,
                    scopeId = credential.ScopeId,
                    scopeName = credential.ScopeName,
                    userId = credential.UserId,
                    tier = credential.Tier,
                    grantedVia = credential.GrantedVia,
                    grantedAt = credential.GrantedAt.ToString("o"),
                    isTransferable = false,
                    platform = "ArdaNova",
                    version = "1.0"
                }
            };

            var json = JsonSerializer.Serialize(metadata, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            return Task.FromResult(Result<string>.Success(json));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to build ARC-19 metadata for credential {CredentialId}", credential.CredentialId);
            return Task.FromResult(Result<string>.Failure("Failed to build ARC-19 metadata."));
        }
    }


    // ===== Value operations: refused, nothing is signed, submitted or recorded =====

    /// <inheritdoc/>
    public Task<Result<SoulboundAsaMintResult>> MintSoulboundASAAsync(
        string recipientAddress, CredentialMetadataInput metadata, CancellationToken ct = default)
        => Refuse<SoulboundAsaMintResult>();

    /// <inheritdoc/>
    public Task<Result<string>> BurnASAAsync(string assetId, CancellationToken ct = default)
        => Refuse<string>();

    /// <inheritdoc/>
    public Task<Result<FungibleAsaCreateResult>> CreateFungibleASAAsync(
        string name, string unitName, ulong totalSupply, string idempotencyKey, CancellationToken ct = default)
        => Refuse<FungibleAsaCreateResult>();

    /// <inheritdoc/>
    public Task<Result<string>> TransferASAAsync(
        string assetId, string recipientAddress, ulong amount, CancellationToken ct = default)
        => Refuse<string>();

    /// <inheritdoc/>
    public Task<Result<string>> ClawbackASAAsync(
        string assetId, string fromAddress, ulong amount, CancellationToken ct = default)
        => Refuse<string>();

    // ===== Read-only queries (indexer) =====

    // ========================================================================
    // GetASAInfoAsync
    // ========================================================================

    /// <inheritdoc/>
    public async Task<Result<AsaInfoDto>> GetASAInfoAsync(string assetId, CancellationToken ct = default)
    {
        try
        {
            var url = $"{_settings.IndexerUrl}/v2/assets/{assetId}";
            var response = await _httpClient.GetAsync(url, ct);

            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return Result<AsaInfoDto>.NotFound($"ASA {assetId} not found");

            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(ct);
            var doc = JsonDocument.Parse(json);
            var asset = doc.RootElement.GetProperty("asset");
            var assetParams = asset.GetProperty("params");

            var asaInfo = new AsaInfoDto
            {
                AssetId = asset.GetProperty("index").GetUInt64().ToString(),
                AssetName = GetOptionalString(assetParams, "name"),
                UnitName = GetOptionalString(assetParams, "unit-name"),
                Total = assetParams.GetProperty("total").GetUInt64(),
                Decimals = assetParams.GetProperty("decimals").GetInt32(),
                DefaultFrozen = GetOptionalBool(assetParams, "default-frozen"),
                Url = GetOptionalString(assetParams, "url"),
                ManagerAddress = GetOptionalString(assetParams, "manager"),
                FreezeAddress = GetOptionalString(assetParams, "freeze"),
                ClawbackAddress = GetOptionalString(assetParams, "clawback"),
                ReserveAddress = GetOptionalString(assetParams, "reserve"),
                CreatorAddress = GetOptionalString(assetParams, "creator"),
                IsDeleted = GetOptionalBool(assetParams, "deleted")
            };

            return Result<AsaInfoDto>.Success(asaInfo);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return Result<AsaInfoDto>.NotFound($"ASA {assetId} not found");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get ASA info for {AssetId}", assetId);
            return Result<AsaInfoDto>.Failure("Failed to get ASA info.");
        }
    }

    // ========================================================================
    // VerifyOwnershipAsync
    // ========================================================================

    /// <inheritdoc/>
    public async Task<Result<bool>> VerifyOwnershipAsync(
        string assetId,
        string address,
        CancellationToken ct = default)
    {
        try
        {
            var accountInfo = await GetAccountAssetsAsync(address, ct);
            if (accountInfo == null)
                return Result<bool>.Success(false);

            if (!TryParseAssetId(assetId, out var assetIdNum))
                return Result<bool>.Failure($"Invalid asset ID format: {assetId}");
            var hasAsset = accountInfo.Any(a => a.AssetId == assetIdNum && a.Amount > 0);

            return Result<bool>.Success(hasAsset);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to verify ownership of ASA {AssetId} for address {Address}", assetId, address);
            return Result<bool>.Failure("Failed to verify ownership.");
        }
    }

    /// <inheritdoc/>
    public async Task<Result<ulong>> GetASABalanceAsync(
        string assetId,
        string address,
        CancellationToken ct = default)
    {
        try
        {
            var accountAssets = await GetAccountAssetsAsync(address, ct);
            if (accountAssets == null)
                return Result<ulong>.Success(0);

            if (!TryParseAssetId(assetId, out var assetIdNum))
                return Result<ulong>.Failure($"Invalid asset ID format: {assetId}");
            var holding = accountAssets.FirstOrDefault(a => a.AssetId == assetIdNum);
            return Result<ulong>.Success(holding?.Amount ?? 0);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get balance of ASA {AssetId} for {Address}", assetId, address);
            return Result<ulong>.Failure("Failed to get ASA balance.");
        }
    }

    // ===== Private helpers =====

    /// <summary>
    /// Gets the asset holdings for an Algorand account from the indexer.
    /// </summary>
    private async Task<List<AssetHolding>?> GetAccountAssetsAsync(string address, CancellationToken ct)
    {
        try
        {
            var url = $"{_settings.IndexerUrl}/v2/accounts/{address}";
            var response = await _httpClient.GetAsync(url, ct);

            if (!response.IsSuccessStatusCode)
                return null;

            var json = await response.Content.ReadAsStringAsync(ct);
            var doc = JsonDocument.Parse(json);
            var account = doc.RootElement.GetProperty("account");

            if (!account.TryGetProperty("assets", out var assets))
                return new List<AssetHolding>();

            var holdings = new List<AssetHolding>();
            foreach (var asset in assets.EnumerateArray())
            {
                holdings.Add(new AssetHolding
                {
                    AssetId = asset.GetProperty("asset-id").GetUInt64(),
                    Amount = asset.GetProperty("amount").GetUInt64()
                });
            }

            return holdings;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get account assets for {Address}", address);
            return null;
        }
    }


    private static string? GetOptionalString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var prop) ? prop.GetString() : null;

    private static bool GetOptionalBool(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.True;

    // ========================================================================
    // Private — Internal Types
    // ========================================================================

    private record AssetHolding
    {
        public ulong AssetId { get; init; }
        public ulong Amount { get; init; }
    }
}