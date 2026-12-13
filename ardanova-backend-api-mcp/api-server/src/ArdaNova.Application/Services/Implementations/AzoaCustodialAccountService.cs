namespace ArdaNova.Application.Services.Implementations;

using System.Security.Cryptography;
using System.Text;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using Microsoft.Extensions.Configuration;

/// <summary>Orchestrates one tenant-bound custodial AZOA account per ArdaNova user.</summary>
public sealed partial class AzoaCustodialAccountService : IAzoaCustodialAccountService
{
    private readonly IRepository<User> _users;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAzoaCustodialAccountGateway _gateway;
    private readonly string _tenantId;
    private readonly bool _allowInsecureDevVerificationUrl;
    private readonly TimeSpan _staleAfter;

    /// <summary>Default age after which a status read is shown as stale.</summary>
    public const int DefaultStaleAfterMinutes = 10;

    /// <summary>The stored check time is refreshed at most this often, so a busy value gate does not write the member row on every read.</summary>
    private static readonly TimeSpan CheckedAtWriteInterval = TimeSpan.FromMinutes(1);

    public AzoaCustodialAccountService(
        IRepository<User> users,
        IUnitOfWork unitOfWork,
        IAzoaCustodialAccountGateway gateway,
        IConfiguration configuration)
    {
        _users = users;
        _unitOfWork = unitOfWork;
        _gateway = gateway;
        _tenantId = configuration["Azoa:TenantId"] ?? string.Empty;
        // Dev-only seam; boot validation refuses this flag in Production (DependencyInjection).
        _allowInsecureDevVerificationUrl = string.Equals(
            configuration["Azoa:AllowInsecureDevVerificationUrl"],
            "true",
            StringComparison.OrdinalIgnoreCase);
        _staleAfter = TimeSpan.FromMinutes(
            int.TryParse(configuration["Azoa:StatusStaleAfterMinutes"], out var minutes) && minutes is > 0 and <= 1440
                ? minutes
                : DefaultStaleAfterMinutes);
    }

    public async Task<Result<AzoaCustodialAccountCapabilitiesDto>> GetCapabilitiesAsync(
        CancellationToken ct = default)
    {
        var result = await _gateway.GetCapabilitiesAsync(ct);
        if (result.IsFailure)
            return MapFailure<AzoaCustodialAccountCapabilities, AzoaCustodialAccountCapabilitiesDto>(result);

        var value = result.Value!;
        if ((value.KycReady && string.IsNullOrWhiteSpace(value.KycProvider))
            || (value.WalletProvisioningReady
                && (!value.CustodyAvailable || !value.BlockchainProviderAvailable))
            || (value.DevelopmentSimulation
                && (!value.KycAvailable || !value.KycReady || value.HostedVerification))
            || (value.Ready
                && (!value.Enabled
                    || !value.IdentityReady
                    || !value.KycReady
                    || !value.WalletProvisioningReady)))
        {
            return Result<AzoaCustodialAccountCapabilitiesDto>.Conflict(
                "AZOA returned inconsistent tenant capability readiness.");
        }

        return Result<AzoaCustodialAccountCapabilitiesDto>.Success(new AzoaCustodialAccountCapabilitiesDto
        {
            Enabled = value.Enabled,
            WalletChain = value.WalletChain,
            CustodyMode = value.CustodyMode,
            CustodyAvailable = value.CustodyAvailable,
            BlockchainProviderAvailable = value.BlockchainProviderAvailable,
            KycProvider = value.KycProvider,
            KycAvailable = value.KycAvailable,
            HostedVerification = value.HostedVerification,
            AcceptsDocumentReferences = value.AcceptsDocumentReferences,
            DevelopmentSimulation = value.DevelopmentSimulation,
            IdentityReady = value.IdentityReady,
            KycReady = value.KycReady,
            WalletProvisioningReady = value.WalletProvisioningReady,
            Ready = value.Ready,
            UnavailableReason = value.UnavailableReason,
        });
    }

    public async Task<Result<AzoaCustodialAccountStatusDto>> EnsureAsync(
        string userId,
        CancellationToken ct = default)
    {
        var userResult = await GetUserAndBindingAsync(userId, ct);
        if (userResult.IsFailure)
            return MapFailure<UserBinding, AzoaCustodialAccountStatusDto>(userResult);

        var context = userResult.Value!;
        var result = await _gateway.EnsureAsync(context.Binding, ct);
        if (result.IsFailure)
            return MapFailure<AzoaCustodialAccountStatus, AzoaCustodialAccountStatusDto>(result);

        return await ValidatePersistAndMapAsync(context.User, context.Binding, result.Value!, ct);
    }

    public async Task<Result<AzoaCustodialAccountStatusDto>> GetStatusAsync(
        string userId,
        CancellationToken ct = default)
    {
        var userResult = await GetUserAndBindingAsync(userId, ct);
        if (userResult.IsFailure)
            return MapFailure<UserBinding, AzoaCustodialAccountStatusDto>(userResult);

        var context = userResult.Value!;
        var result = await _gateway.GetStatusAsync(context.Binding, ct);
        if (result.IsFailure)
            return MapFailure<AzoaCustodialAccountStatus, AzoaCustodialAccountStatusDto>(result);

        return await ValidatePersistAndMapAsync(context.User, context.Binding, result.Value!, ct);
    }

    public async Task<Result<AzoaCustodialAccountStatusDto>> GetDisplayStatusAsync(
        string userId,
        CancellationToken ct = default)
    {
        var live = await GetStatusAsync(userId, ct);
        // Only "the node could not answer" falls back; a refusal, a missing account or a bad binding is reported as it is.
        if (live.IsSuccess || live.Type is not (ResultType.Conflict or ResultType.Failure))
            return live;

        var user = await _users.GetByIdAsync(userId, ct);
        if (user?.azoaStatusCheckedAt is not { } lastChecked)
            return live;

        return Result<AzoaCustodialAccountStatusDto>.Success(new AzoaCustodialAccountStatusDto
        {
            AvatarId = user.azoaAvatarId,
            WalletId = user.azoaWalletId,
            WalletAddress = user.azoaWalletAddress,
            KycStatus = AzoaKycStatus.Unknown,
            Ready = false,
            UnavailableReason = "We could not reach AZOA just now, so this is the last known state.",
            CheckedAt = new DateTimeOffset(DateTime.SpecifyKind(lastChecked, DateTimeKind.Utc)),
            Stale = DateTime.UtcNow - lastChecked > _staleAfter,
            VerificationLevel = user.verificationLevel.ToString(),
        });
    }

    public async Task<Result<AzoaBusinessVerification>> GetBusinessVerificationAsync(CancellationToken ct = default)
    {
        var result = await _gateway.GetBusinessVerificationAsync(ct);
        return result.IsFailure ? MapFailure<AzoaBusinessVerification, AzoaBusinessVerification>(result) : result;
    }

    public async Task<Result<AzoaKycSessionDto>> BeginKycAsync(
        string userId,
        CancellationToken ct = default)
    {
        var userResult = await GetUserAndBindingAsync(userId, ct);
        if (userResult.IsFailure)
            return MapFailure<UserBinding, AzoaKycSessionDto>(userResult);

        // The node resolves the person's account before it starts a session; ensure is idempotent, so a member
        // who never ran Account setup gets the account here instead of a bare 404.
        var context = userResult.Value!;
        var ensured = await _gateway.EnsureAsync(context.Binding, ct);
        if (ensured.IsFailure)
            return MapFailure<AzoaCustodialAccountStatus, AzoaKycSessionDto>(ensured);

        var attemptBinding = context.Binding with
        {
            KycSessionIdempotencyKey = KycAttemptKey(context.Binding, DateTime.UtcNow),
        };
        var result = await _gateway.BeginKycAsync(attemptBinding, ct);
        if (result.IsFailure)
            return MapFailure<AzoaKycSession, AzoaKycSessionDto>(result);

        var value = result.Value!;
        if (string.IsNullOrWhiteSpace(value.Provider)
            || value.Provider.Length > 100
            || value.Instructions?.Length > 2000)
        {
            return Result<AzoaKycSessionDto>.Conflict(
                "AZOA returned invalid KYC session metadata.");
        }

        if (value.HostedVerification
            && (string.IsNullOrWhiteSpace(value.VerificationUrl)
                || !IsSafeHostedVerificationUrl(value.VerificationUrl)
                || value.ExpiresAt is null
                || value.ExpiresAt <= DateTime.UtcNow))
        {
            return Result<AzoaKycSessionDto>.Conflict(
                "AZOA returned an invalid hosted verification destination.");
        }

        if (value.DevelopmentSimulation
            && (value.HostedVerification || !string.IsNullOrWhiteSpace(value.VerificationUrl)))
        {
            return Result<AzoaKycSessionDto>.Conflict(
                "AZOA returned inconsistent development simulation metadata.");
        }

        if (!value.HostedVerification && !value.DevelopmentSimulation)
        {
            return Result<AzoaKycSessionDto>.Conflict(
                "AZOA returned a KYC session without an ArdaNova-supported verification method.");
        }

        return Result<AzoaKycSessionDto>.Success(new AzoaKycSessionDto
        {
            Provider = value.Provider,
            HostedVerification = value.HostedVerification,
            AcceptsDocumentReferences = value.AcceptsDocumentReferences,
            DevelopmentSimulation = value.DevelopmentSimulation,
            VerificationUrl = value.VerificationUrl,
            ExpiresAt = value.ExpiresAt,
            Instructions = value.Instructions,
        });
    }

    private async Task<Result<UserBinding>> GetUserAndBindingAsync(string userId, CancellationToken ct)
    {
        if (BindingFor(_tenantId, userId) is null)
            return Result<UserBinding>.Conflict("AZOA tenant-bound custodial account onboarding is not configured.");

        var user = await _users.GetByIdAsync(userId, ct);
        if (user is null)
            return Result<UserBinding>.NotFound("User not found.");

        return Result<UserBinding>.Success(new UserBinding(user, BindingFor(_tenantId, user.id)!));
    }

    /// <summary>The tenant-scoped binding for one member (the same keys every caller of the node must use); null when the tenant id is not configured.</summary>
    public static AzoaCustodialAccountBinding? BindingFor(string? tenantConfiguration, string userId)
        => Guid.TryParse(tenantConfiguration, out var tenantId)
            ? new AzoaCustodialAccountBinding(
                tenantId.ToString("D"),
                userId,
                StableIdempotencyKey("ardanova-custodial-account", tenantId.ToString("D"), userId),
                StableIdempotencyKey("ardanova-kyc-session", tenantId.ToString("D"), userId))
            : null;

    private async Task<Result<AzoaCustodialAccountStatusDto>> ValidatePersistAndMapAsync(
        User user,
        AzoaCustodialAccountBinding binding,
        AzoaCustodialAccountStatus status,
        CancellationToken ct)
    {
        if (!string.Equals(status.TenantId, binding.TenantId, StringComparison.Ordinal)
            || !string.Equals(status.ArdaNovaUserId, binding.ArdaNovaUserId, StringComparison.Ordinal))
        {
            return Result<AzoaCustodialAccountStatusDto>.Conflict(
                "AZOA returned a custodial account bound to a different tenant or user.");
        }

        if (status.IsMinimal)
            return Result<AzoaCustodialAccountStatusDto>.Success(new()
            {
                AvatarId = user.azoaAvatarId, WalletId = user.azoaWalletId, WalletAddress = user.azoaWalletAddress,
                KycStatus = AzoaKycStatus.Unknown, Ready = false, UnavailableReason = status.UnavailableReason,
                Ownership = status.Ownership, Consent = status.Consent,
                ConsentScopes = status.ConsentScopes ?? [], ConsentExpiresAt = status.ConsentExpiresAt,
                CheckedAt = DateTimeOffset.UtcNow, VerificationLevel = user.verificationLevel.ToString(),
            });

        // An attested verdict the node reports ready without honouring is a contradiction; refuse rather than guess which half is true.
        if (status.Verification is { Source: AzoaVerificationSource.OperatorAttested, AttestedInTestPosture: false }
            && (status.Ready || status.KycReady))
        {
            return Result<AzoaCustodialAccountStatusDto>.Conflict(
                "AZOA returned an attested verification as ready outside a test posture.");
        }

        if (status.IdentityReady != !string.IsNullOrWhiteSpace(status.AvatarId)
            || status.WalletReady != (!string.IsNullOrWhiteSpace(status.WalletId)
                && !string.IsNullOrWhiteSpace(status.WalletAddress))
            || (status.KycStatus == AzoaKycStatus.Approved && !status.IdentityReady)
            || (status.Ready
                && (!status.IdentityReady
                    || !status.KycReady
                    || status.KycStatus != AzoaKycStatus.Approved
                    || !status.WalletReady)))
        {
            return Result<AzoaCustodialAccountStatusDto>.Conflict(
                "AZOA returned inconsistent custodial account readiness.");
        }

        var claimedWallet = status.Ownership == "claimed" && status.Consent == "granted"
            && status.ConsentScopes?.Contains("kyc:read", StringComparer.Ordinal) == true;
        var bindingError = StableReferenceError("avatar", user.azoaAvatarId, status.AvatarId)
            ?? (claimedWallet ? null : StableReferenceError("wallet", user.azoaWalletId, status.WalletId))
            ?? (claimedWallet ? null : StableReferenceError("wallet address", user.azoaWalletAddress, status.WalletAddress));
        if (bindingError is not null)
            return Result<AzoaCustodialAccountStatusDto>.Conflict(bindingError);

        var projectedVerificationLevel = ProjectVerificationLevel(user, status.KycStatus, status.Verification);
        var bindingChanges = (claimedWallet && (user.azoaWalletId != status.WalletId || user.azoaWalletAddress != status.WalletAddress)) ||
            (string.IsNullOrWhiteSpace(user.azoaAvatarId) && !string.IsNullOrWhiteSpace(status.AvatarId))
            || (string.IsNullOrWhiteSpace(user.azoaWalletId) && !string.IsNullOrWhiteSpace(status.WalletId))
            || (string.IsNullOrWhiteSpace(user.azoaWalletAddress) && !string.IsNullOrWhiteSpace(status.WalletAddress))
            || user.verificationLevel != projectedVerificationLevel;
        var readAt = DateTime.UtcNow;
        var checkedAtDue = user.azoaStatusCheckedAt is not { } lastWritten || readAt - lastWritten >= CheckedAtWriteInterval;

        if (bindingChanges || checkedAtDue)
        {
            user.azoaAvatarId ??= status.AvatarId;
            if (claimedWallet)
            {
                user.azoaWalletId = status.WalletId;
                user.azoaWalletAddress = status.WalletAddress;
            }
            else
            {
                user.azoaWalletId ??= status.WalletId;
                user.azoaWalletAddress ??= status.WalletAddress;
            }
            user.verificationLevel = projectedVerificationLevel;
            if (checkedAtDue)
                user.azoaStatusCheckedAt = readAt;
            if (bindingChanges)
                user.updatedAt = readAt;
            await _users.UpdateAsync(user, ct);
            await _unitOfWork.SaveChangesAsync(ct);
        }

        var verification = status.Verification;
        return Result<AzoaCustodialAccountStatusDto>.Success(new AzoaCustodialAccountStatusDto
        {
            VerificationSource = verification is null ? null : WireSource(verification.Source),
            VerifiedAt = verification?.VerifiedAt,
            CheckedAt = new DateTimeOffset(readAt, TimeSpan.Zero),
            IsTestVerification = verification?.Source == AzoaVerificationSource.OperatorAttested,
            Stale = false, // a live read is fresh; only the last-known fallback is stale (GetDisplayStatusAsync)
            VerificationLevel = user.verificationLevel.ToString(),
            AvatarId = user.azoaAvatarId,
            WalletId = user.azoaWalletId,
            WalletAddress = user.azoaWalletAddress,
            KycStatus = status.KycStatus,
            IdentityReady = status.IdentityReady,
            KycReady = status.KycReady,
            WalletReady = status.WalletReady,
            Ready = status.Ready,
            UnavailableReason = status.UnavailableReason,
            ReviewDueAt = status.ReviewDueAt,
            Ownership = status.Ownership, Consent = status.Consent,
            ConsentScopes = status.ConsentScopes ?? [], ConsentExpiresAt = status.ConsentExpiresAt,
        });
    }

    /// <summary>How long one start-verification key dedupes double-clicks (see AGENTS.md "KYC attempt key").</summary>
    public static readonly TimeSpan KycAttemptWindow = TimeSpan.FromMinutes(10);

    /// <summary>The binding's key plus a time bucket: a click in the same window replays, the next window gets a fresh claim.</summary>
    public static string KycAttemptKey(AzoaCustodialAccountBinding binding, DateTime nowUtc)
        => $"{binding.KycSessionIdempotencyKey}:{nowUtc.Ticks / KycAttemptWindow.Ticks}";

    private static string StableIdempotencyKey(string operation, string tenantId, string userId)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes($"{tenantId}\n{userId}"));
        return $"{operation}:{Convert.ToHexString(digest).ToLowerInvariant()}";
    }

    // The sole writer of User.verificationLevel: KycService no longer mutates it (see
    // KycService.ApproveAsync), so this AZOA-sourced projection is authoritative end to end.
    //
    // UnderReview is NEUTRAL: it neither promotes nor demotes. A person already at PRO who is
    // pulled into a compliance review keeps their level while the review is open, because a
    // demotion here is a visible, unexplained punishment for a question no one has answered
    // yet - most often a name collision. The value gates stay closed regardless: readiness is
    // decided by status.Ready / KycReady, never by verificationLevel, so keeping the level does
    // NOT open a value action. Only a rejection demotes.
    // An attested verdict counts only while the node honours it (attestedInTestPosture); otherwise it is not an approval here.
    private static VerificationLevel ProjectVerificationLevel(User user, AzoaKycStatus reported, AzoaVerification? verification)
    {
        var status = reported == AzoaKycStatus.Approved
            && verification is { Source: AzoaVerificationSource.OperatorAttested, AttestedInTestPosture: false }
                ? AzoaKycStatus.Unknown
                : reported;

        if (status == AzoaKycStatus.Approved && user.verificationLevel < VerificationLevel.PRO)
            return VerificationLevel.PRO;

        if (status == AzoaKycStatus.UnderReview)
            return user.verificationLevel;

        if (status != AzoaKycStatus.Approved && user.verificationLevel == VerificationLevel.PRO)
            return user.emailVerified.HasValue ? VerificationLevel.VERIFIED : VerificationLevel.ANONYMOUS;

        return user.verificationLevel;
    }

    /// <summary>The wire spelling the node and the member status read use.</summary>
    internal static string WireSource(AzoaVerificationSource source)
        => source == AzoaVerificationSource.OperatorAttested ? "operator-attested" : "vendor";

    private static string? StableReferenceError(string label, string? existing, string? returned)
        => !string.IsNullOrWhiteSpace(existing)
            && !string.IsNullOrWhiteSpace(returned)
            && !string.Equals(existing, returned, StringComparison.Ordinal)
                ? $"AZOA returned a different {label} for an existing custodial account binding."
                : null;

    private bool IsSafeHostedVerificationUrl(string value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && string.IsNullOrEmpty(uri.UserInfo)
            && (uri.Scheme == Uri.UriSchemeHttps
                // Dev-only: the local KYC vendor sidecar serves plain http on loopback.
                || (_allowInsecureDevVerificationUrl
                    && uri.Scheme == Uri.UriSchemeHttp
                    && uri.IsLoopback));

    private static Result<TOut> MapFailure<TIn, TOut>(Result<TIn> source)
    {
        var error = source.Error ?? "AZOA custodial account operation failed.";
        Result<TOut> mapped = source.Type switch
        {
            ResultType.NotFound => Result<TOut>.NotFound(error),
            ResultType.Forbidden => Result<TOut>.Forbidden(error),
            ResultType.Unauthorized => Result<TOut>.Unauthorized(error),
            ResultType.Conflict => Result<TOut>.Conflict(error),
            ResultType.ValidationError => Result<TOut>.ValidationError(error),
            ResultType.BadRequest => Result<TOut>.BadRequest(error),
            _ => Result<TOut>.Failure(error),
        };
        return mapped.WithCode(source.Code);
    }

    private sealed record UserBinding(User User, AzoaCustodialAccountBinding Binding);
}
