namespace ArdaNova.Application.DTOs;

public enum AzoaKycStatus
{
    Unknown,
    Pending,
    Approved,
    Rejected,

    /// <summary>
    /// Identity verified, but an additional compliance check still owes a human
    /// decision. Neither approved nor rejected, and closed to value until it
    /// resolves. Names must match AZOA's TenantKycStatus member for member: the
    /// gateway parses the wire value by name, and an unknown member turns a real
    /// state into "AZOA returned an invalid KYC state".
    /// </summary>
    UnderReview,
}

/// <summary>Authoritative AZOA account, wallet, and KYC readiness without custody material.</summary>
public sealed record AzoaCustodialAccountStatusDto
{
    public string Ownership { get; init; } = "custodial";
    public string Consent { get; init; } = "granted";
    public IReadOnlyList<string> ConsentScopes { get; init; } = [];
    public DateTimeOffset? ConsentExpiresAt { get; init; }
    public string? AvatarId { get; init; }
    public string? WalletId { get; init; }
    public string? WalletAddress { get; init; }
    public AzoaKycStatus KycStatus { get; init; }
    public bool IdentityReady { get; init; }
    public bool KycReady { get; init; }
    public bool WalletReady { get; init; }
    public bool Ready { get; init; }
    public string? UnavailableReason { get; init; }

    /// <summary>When the open compliance review is due a decision; null unless <see cref="AzoaKycStatus.UnderReview"/>.</summary>
    public DateTimeOffset? ReviewDueAt { get; init; }

    /// <summary>"vendor" or "operator-attested"; null when the node reported no verdict.</summary>
    public string? VerificationSource { get; init; }

    /// <summary>When the node's verdict was made.</summary>
    public DateTimeOffset? VerifiedAt { get; init; }

    /// <summary>When ArdaNova read this status from the node (the last known read when <see cref="Stale"/>).</summary>
    public DateTimeOffset? CheckedAt { get; init; }

    /// <summary>The verdict is an operator attestation made for testing, so the member sees "Test verification".</summary>
    public bool IsTestVerification { get; init; }

    /// <summary>The read is older than the configured age (default 10 minutes). A live read is never stale; only the last-known fallback (node unreachable) can be.</summary>
    public bool Stale { get; init; }

    /// <summary>Display-only cached level (ANONYMOUS, VERIFIED, PRO); never a gate.</summary>
    public string? VerificationLevel { get; init; }
}

/// <summary>Runtime custody and KYC capabilities reported by the selected AZOA node.</summary>
public sealed record AzoaCustodialAccountCapabilitiesDto
{
    public bool Enabled { get; init; }
    public string WalletChain { get; init; } = string.Empty;
    public string CustodyMode { get; init; } = string.Empty;
    public bool CustodyAvailable { get; init; }
    public bool BlockchainProviderAvailable { get; init; }
    public string KycProvider { get; init; } = string.Empty;
    public bool KycAvailable { get; init; }
    public bool HostedVerification { get; init; }
    public bool AcceptsDocumentReferences { get; init; }
    public bool DevelopmentSimulation { get; init; }
    public bool IdentityReady { get; init; }
    public bool KycReady { get; init; }
    public bool WalletProvisioningReady { get; init; }
    public bool Ready { get; init; }
    public string? UnavailableReason { get; init; }
}

/// <summary>Provider-neutral KYC session; no provider credentials or document data.</summary>
public sealed record AzoaKycSessionDto
{
    public string Provider { get; init; } = string.Empty;
    public bool HostedVerification { get; init; }
    public bool AcceptsDocumentReferences { get; init; }
    public bool DevelopmentSimulation { get; init; }
    public string? VerificationUrl { get; init; }
    public DateTime? ExpiresAt { get; init; }
    public string? Instructions { get; init; }
}
