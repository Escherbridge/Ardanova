namespace ArdaNova.Application.Services.Interfaces;

using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;

public interface IAzoaCustodialAccountService
{
    Task<Result<AzoaCustodialAccountCapabilitiesDto>> GetCapabilitiesAsync(CancellationToken ct = default);
    Task<Result<AzoaCustodialAccountStatusDto>> EnsureAsync(string userId, CancellationToken ct = default);
    Task<Result<AzoaCustodialAccountStatusDto>> GetStatusAsync(string userId, CancellationToken ct = default);

    /// <summary>The member's own status read: the live read, or the last known state marked stale when the node cannot answer. Never used by a value gate.</summary>
    Task<Result<AzoaCustodialAccountStatusDto>> GetDisplayStatusAsync(string userId, CancellationToken ct = default);

    /// <summary>The tenant's business verification as the node reports it; a malformed or unknown-source answer is a failure, never a pass.</summary>
    Task<Result<AzoaBusinessVerification>> GetBusinessVerificationAsync(CancellationToken ct = default);

    Task<Result<AzoaKycSessionDto>> BeginKycAsync(string userId, CancellationToken ct = default);
}

/// <summary>Whether this deployment's economy is practice-only (no real value), so a test verification may stand. Unknown is never practice.</summary>
public interface IAzoaVerificationPosture
{
    Task<bool> IsPracticeEconomyAsync(CancellationToken ct = default);
}

/// <summary>Tenant-scoped AZOA custody boundary; request and response contain no secret material.</summary>
public interface IAzoaCustodialAccountGateway
{
    Task<Result<AzoaCustodialAccountCapabilities>> GetCapabilitiesAsync(CancellationToken ct = default);

    Task<Result<AzoaCustodialAccountStatus>> EnsureAsync(
        AzoaCustodialAccountBinding binding,
        CancellationToken ct = default);

    Task<Result<AzoaCustodialAccountStatus>> GetStatusAsync(
        AzoaCustodialAccountBinding binding,
        CancellationToken ct = default);

    Task<Result<AzoaKycSession>> BeginKycAsync(
        AzoaCustodialAccountBinding binding,
        CancellationToken ct = default);

    /// <summary>The tenant's business verification; a gateway that cannot read it fails closed.</summary>
    Task<Result<AzoaBusinessVerification>> GetBusinessVerificationAsync(CancellationToken ct = default)
        => Task.FromResult(Result<AzoaBusinessVerification>.Conflict("The business verification could not be read."));
}

/// <summary>Where a verdict came from; anything else the node sends is refused before it reaches this type.</summary>
public enum AzoaVerificationSource
{
    Vendor,
    OperatorAttested,
}

/// <summary>The node's identity verdict with provenance; carries no personal data.</summary>
public sealed record AzoaVerification(
    string Status,
    string? Level,
    AzoaVerificationSource Source,
    DateTimeOffset? VerifiedAt,
    DateTimeOffset? ExpiresAt,
    bool AttestedInTestPosture);

/// <summary>The tenant's business (KYB) verdict with provenance.</summary>
public sealed record AzoaBusinessVerification(
    string Status,
    bool Verified,
    AzoaVerificationSource Source,
    bool AttestedInTestPosture,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? ReviewedAt);

public sealed record AzoaCustodialAccountBinding(
    string TenantId,
    string ArdaNovaUserId,
    string IdempotencyKey,
    string KycSessionIdempotencyKey);

public sealed record AzoaCustodialAccountStatus(
    string TenantId,
    string ArdaNovaUserId,
    string? AvatarId,
    string? WalletId,
    string? WalletAddress,
    AzoaKycStatus KycStatus,
    bool IdentityReady,
    bool KycReady,
    bool WalletReady,
    bool Ready,
    string? UnavailableReason = null,
    DateTimeOffset? ReviewDueAt = null,
    string Ownership = "custodial",
    string Consent = "granted",
    IReadOnlyList<string>? ConsentScopes = null,
    DateTimeOffset? ConsentExpiresAt = null,
    bool IsMinimal = false,
    AzoaVerification? Verification = null);

public sealed record AzoaCustodialAccountCapabilities(
    bool Enabled,
    string WalletChain,
    string CustodyMode,
    bool CustodyAvailable,
    bool BlockchainProviderAvailable,
    string KycProvider,
    bool KycAvailable,
    bool HostedVerification,
    bool AcceptsDocumentReferences,
    bool IdentityReady,
    bool KycReady,
    bool WalletProvisioningReady,
    bool Ready,
    bool DevelopmentSimulation = false,
    string? UnavailableReason = null);

public sealed record AzoaKycSession(
    string Provider,
    bool HostedVerification,
    bool AcceptsDocumentReferences,
    string? VerificationUrl,
    DateTime? ExpiresAt,
    string? Instructions,
    bool DevelopmentSimulation = false);
