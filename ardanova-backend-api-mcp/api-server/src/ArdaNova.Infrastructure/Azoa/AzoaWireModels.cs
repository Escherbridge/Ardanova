namespace ArdaNova.Infrastructure.Azoa;

using System.Text.Json.Serialization;

/// <summary>
/// Wire shape of the AZOA node's envelope (<c>AZOAResult&lt;T&gt;</c>): the node
/// returns <c>{ isError, message, result }</c>. We deserialize into this and then
/// translate into ArdaNova's <c>Result&lt;T&gt;</c> at the client boundary.
/// </summary>
internal sealed class AzoaResultEnvelope<T>
{
    [JsonPropertyName("isError")]
    public bool IsError { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("result")]
    public T? Result { get; set; }

    /// <summary>The node's stable failure discriminator (for example <c>NOT_FOUND</c>), when it sent one.</summary>
    [JsonPropertyName("code")]
    public string? Code { get; set; }
}

// ── Allocation door (§6) ──────────────────────────────────────────────────────

public enum AzoaAllocationKind
{
    /// <summary>Retired for tenants (D47): the node answers 400. Kept so the numbering matches the node's.</summary>
    Mint = 0,
    Transfer = 1,
    /// <summary>Draws existing units from a named reserve partition; the tenant-facing default.</summary>
    IssueUnits = 2
}

public sealed class AzoaAllocationRequest
{
    [JsonPropertyName("kind")] public AzoaAllocationKind Kind { get; set; } = AzoaAllocationKind.IssueUnits;
    [JsonPropertyName("chainType")] public string ChainType { get; set; } = string.Empty;

    /// <summary>Already-decided amount as an opaque string. AZOA derives no economics (§1, §3).</summary>
    [JsonPropertyName("amount")] public string Amount { get; set; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("assetId")] public string? AssetId { get; set; }

    /// <summary>Transfer only: the existing asset record to move.</summary>
    [JsonPropertyName("assetRecordId")] public Guid? AssetRecordId { get; set; }

    /// <summary>IssueUnits only: the reserve partition the units are drawn from (1-64 of letters, digits, '-', '_').</summary>
    [JsonPropertyName("partition")] public string? Partition { get; set; }

    /// <summary>IssueUnits only: free-text reason, bounded by the node.</summary>
    [JsonPropertyName("purpose")] public string? Purpose { get; set; }

    [JsonPropertyName("metadata")] public Dictionary<string, string> Metadata { get; set; } = new();
    [JsonPropertyName("memo")] public string? Memo { get; set; }
}

public sealed class AzoaAllocationResult
{
    [JsonPropertyName("userId")] public Guid AvatarId { get; set; }
    [JsonPropertyName("walletId")] public Guid WalletId { get; set; }
    [JsonPropertyName("walletAddress")] public string WalletAddress { get; set; } = string.Empty;
    [JsonPropertyName("walletProvisioned")] public bool WalletProvisioned { get; set; }
    [JsonPropertyName("operationId")] public Guid OperationId { get; set; }

    /// <summary>True when the idempotency key replayed an existing op — no second value move (§6, §7).</summary>
    [JsonPropertyName("replayed")] public bool Replayed { get; set; }
    [JsonPropertyName("idempotencyKey")] public string IdempotencyKey { get; set; } = string.Empty;

    /// <summary>The caller-authoritative amount before the node fee, in base units.</summary>
    [JsonPropertyName("grossAmount")] public string? GrossAmount { get; set; }

    /// <summary>The node fee retained from this allocation, in base units.</summary>
    [JsonPropertyName("nodeFeeAmount")] public string? NodeFeeAmount { get; set; }

    /// <summary>The amount that reached the recipient after the fee, in base units.</summary>
    [JsonPropertyName("netAmount")] public string? NetAmount { get; set; }
}

// ── Wallet generate (caller-self-scoped; pre-KYC OK, §11.4) ────────────────────

public sealed class AzoaWalletGenerateRequest
{
    [JsonPropertyName("chainType")] public string ChainType { get; set; } = string.Empty;
    [JsonPropertyName("label")] public string? Label { get; set; }
    [JsonPropertyName("isDefault")] public bool IsDefault { get; set; }
}

public sealed class AzoaWallet
{
    [JsonPropertyName("id")] public Guid Id { get; set; }
    [JsonPropertyName("address")] public string? Address { get; set; }
    [JsonPropertyName("chainType")] public string? ChainType { get; set; }
}
