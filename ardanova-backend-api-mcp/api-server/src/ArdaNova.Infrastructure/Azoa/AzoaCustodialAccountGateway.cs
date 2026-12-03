namespace ArdaNova.Infrastructure.Azoa;

using System.Text.Json.Serialization;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tenant-scoped transport for AZOA-owned identity, custody, and KYC.</summary>
public sealed class AzoaCustodialAccountGateway
    : IAzoaCustodialAccountGateway, IAzoaConsentRevocationGateway, IAzoaTargetedHandoffGateway, IAzoaMemberLinkGateway
{
    /// <summary>The node's offboard route for the implied provisioning grant; a constant, never caller-supplied.</summary>
    /// <remarks>Allowed by <c>AzoaNodeRoutePolicy.IsProvisionedConsentPath</c>, which names this gateway as its consumer.</remarks>
    private const string ProvisionedConsentPath = "/api/tenant/consent/provisioned";

    private readonly IAzoaCustodialNodeClient _node;
    private readonly IHttpClientFactory? _httpClientFactory;
    private readonly ILogger _logger;
    private readonly TimeProvider _clock;

    // The transport arguments are optional so the pre-existing single-argument composition in
    // AzoaCustodialAccountGatewayTests still builds; the container fills all three, because both
    // IHttpClientFactory (AddHttpClient) and ILogger<T> (AddLogging) are registered. A gateway
    // built without them can read and provision but CANNOT withdraw - see ResolveCustodyTransport.
    public AzoaCustodialAccountGateway(
        IAzoaCustodialNodeClient node,
        IHttpClientFactory? httpClientFactory = null,
        ILogger<AzoaCustodialAccountGateway>? logger = null,
        TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _node = node;
        _httpClientFactory = httpClientFactory;
        _logger = logger ?? (ILogger)NullLogger<AzoaCustodialAccountGateway>.Instance;
    }

    public async Task<Result<AzoaCustodialAccountCapabilities>> GetCapabilitiesAsync(
        CancellationToken ct = default)
    {
        var result = await _node.GetAsync<CapabilitiesWire>(
            "/api/tenant/custodial-accounts/capabilities",
            ct);
        if (result.IsFailure)
            return MapFailure<CapabilitiesWire, AzoaCustodialAccountCapabilities>(result);

        var value = result.Value!;
        return Result<AzoaCustodialAccountCapabilities>.Success(new(
            value.Enabled,
            value.WalletChain ?? string.Empty,
            value.CustodyMode ?? string.Empty,
            value.CustodyAvailable,
            value.BlockchainProviderAvailable,
            value.KycProvider ?? string.Empty,
            value.KycAvailable,
            value.HostedVerification,
            value.AcceptsDocumentReferences,
            value.IdentityReady,
            value.KycReady,
            value.WalletProvisioningReady,
            value.Ready,
            value.DevelopmentSimulation,
            value.UnavailableReason));
    }

    public async Task<Result<AzoaCustodialAccountStatus>> EnsureAsync(
        AzoaCustodialAccountBinding binding,
        CancellationToken ct = default)
    {
        var result = await _node.PutAsync<StatusWire>(
            AccountPath(binding.ArdaNovaUserId),
            body: null,
            binding.IdempotencyKey,
            ct);
        return MapStatus(result, binding);
    }

    public async Task<Result<AzoaCustodialAccountStatus>> GetStatusAsync(
        AzoaCustodialAccountBinding binding,
        CancellationToken ct = default)
    {
        var result = await _node.GetAsync<StatusWire>(AccountPath(binding.ArdaNovaUserId), ct);
        return MapStatus(result, binding);
    }

    public async Task<Result<AzoaKycSession>> BeginKycAsync(
        AzoaCustodialAccountBinding binding,
        CancellationToken ct = default)
    {
        var result = await _node.PostAsync<KycSessionWire>(
            $"{AccountPath(binding.ArdaNovaUserId)}/kyc/session",
            body: null,
            binding.KycSessionIdempotencyKey,
            ct);
        if (result.IsFailure)
            return MapFailure<KycSessionWire, AzoaKycSession>(result);

        var value = result.Value!;
        return Result<AzoaKycSession>.Success(new(
            value.Provider ?? string.Empty,
            value.HostedVerification,
            value.AcceptsDocumentReferences,
            value.VerificationUrl,
            value.ExpiresAt,
            value.Instructions,
            value.DevelopmentSimulation));
    }

    /// <summary>Hands one person's standing provisioning permission back to them at the node.</summary>
    public bool CanRevokeConsent => ResolveCustodyTransport() is not null;

    public async Task<Result<AzoaConsentRevocation>> RevokeProvisionedConsentAsync(
        string ardaNovaUserId,
        CancellationToken ct = default)
    {
        // The subject is the authenticated actor and nothing else. Refusing a blank one HERE,
        // where the grant is actually ended, means no present or future caller can withdraw
        // "somebody's" permission by omitting an identity.
        var externalUserId = ardaNovaUserId?.Trim();
        if (string.IsNullOrEmpty(externalUserId))
        {
            return Result<AzoaConsentRevocation>.ValidationError(
                "A person must be identified before their permission can be withdrawn.");
        }

        // The gate for this route family, exactly as AzoaCashOutClient.ListAsync does it: the
        // predicate runs on the BARE path (IsSafeApiPath refuses a '?' outright) and the only
        // thing appended afterwards is an EscapeDataString'd identity, which cannot carry '?',
        // '#', '&' or '/'. So the custody credential cannot be aimed anywhere but this route.
        if (!AzoaNodeRoutePolicy.IsProvisionedConsentPath(ProvisionedConsentPath))
        {
            // A configuration fault, never the person's KYB: the code keeps MoneyRefusal from
            // reading this Forbidden as the custodial route family's KYB gate.
            return Result<AzoaConsentRevocation>.Forbidden(
                "The AZOA custody credential is restricted to tenant custody endpoints.")
                .WithCode(UpstreamFailureCodes.RouteNotAllowed);
        }

        var transport = ResolveCustodyTransport();
        if (transport is null)
        {
            _logger.LogError(
                "AZOA custody transport is unconfigured; a permission withdrawal could not be sent.");
            return Result<AzoaConsentRevocation>.Failure(
                "We could not reach the operator to hand your permission back. Nothing was changed.")
                .WithCode(UpstreamFailureCodes.TransportNotConfigured);
        }

        var request = new HttpRequestMessage(
            HttpMethod.Delete,
            $"{ProvisionedConsentPath}?externalUserId={Uri.EscapeDataString(externalUserId)}");

        var result = await AzoaNodeClient.SendAsync<int>(transport, _logger, request, ct);
        if (result.IsFailure)
            return MapFailure<int, AzoaConsentRevocation>(result);

        // The node answers with how many live grants it ended. Zero is a SUCCESS: the permission
        // is not in force, which is exactly what the person asked for - it was simply already
        // withdrawn (or never issued). Only the timestamp distinguishes the two.
        var withdrawn = result.Value;
        return Result<AzoaConsentRevocation>.Success(new AzoaConsentRevocation(
            Revoked: true,
            RevokedAt: withdrawn > 0 ? DateTimeOffset.UtcNow : (DateTimeOffset?)null,
            PermissionsWithdrawn: withdrawn));
    }

    public async Task<Result<AzoaConsentRevocation>> RevokeClaimedConsentAsync(string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId)) return Result<AzoaConsentRevocation>.ValidationError("An account is required.");
        var path = $"{AccountPath(userId)}/consent";
        var transport = ResolveCustodyTransport();
        if (transport is null || !AzoaNodePathPolicy.IsCustodialPath(path))
            return Result<AzoaConsentRevocation>.Conflict("Account permission could not be withdrawn.");
        var result = await AzoaNodeClient.SendAsync<RelinquishWire>(transport, _logger,
            new HttpRequestMessage(HttpMethod.Delete, path), ct);
        return result.IsSuccess && result.Value is { } value
            ? Result<AzoaConsentRevocation>.Success(new(true, value.RevokedCount > 0 ? value.RelinquishedAt : null, value.RevokedCount))
            : MapFailure<RelinquishWire, AzoaConsentRevocation>(result);
    }

    // The custody credential lives on the typed client registered as
    // AddHttpClient<IAzoaCustodialNodeClient, AzoaCustodialNodeClient> (Infrastructure
    // DependencyInjection.cs:110). IHttpClientFactory names that registration after the SERVICE
    // type; the implementation name is tried as a fallback, so both plausible conventions resolve
    // (ConsentRevokeChainTests exercises each name on its own). Returning null rather than a bare
    // HttpClient keeps an unconfigured transport fail-closed instead of posting into the void.
    private HttpClient? ResolveCustodyTransport()
    {
        if (_httpClientFactory is null)
            return null;

        var client = _httpClientFactory.CreateClient(nameof(IAzoaCustodialNodeClient));
        if (client.BaseAddress is null)
            client = _httpClientFactory.CreateClient(nameof(AzoaCustodialNodeClient));

        return client.BaseAddress is null ? null : client;
    }

    /// <summary>Most restarts ONE call walks (2 AZOA calls each); a bound per request, never a lifetime cap.</summary>
    private const int MaximumWalkSteps = 8;

    /// <summary>Slack before this server's clock calls a pending handoff expired; AZOA's clock decides.</summary>
    private static readonly TimeSpan ExpiryLeeway = TimeSpan.FromMinutes(2);

    public Task<Result<AccountHandoff>> BeginHandoffAsync(string externalSubject, string email,
        string returnUrl, string? requestId, CancellationToken ct)
        => BeginHandoffAsync(externalSubject, email, returnUrl, requestId, null, null, false, ct);

    // Attempt keys: first, then one per previous request id. No stored state; AZOA replays each key.
    public async Task<Result<AccountHandoff>> BeginHandoffAsync(string externalSubject, string email,
        string returnUrl, string? requestId, string? expectedTarget, string? memberLabel, bool restartStubDelivery, CancellationToken ct)
    {
        // memberLabel is optional on the node; omitted entirely when there is none.
        object body = memberLabel is null ? new { deliveryEmail = email, returnUrl } : new { deliveryEmail = email, returnUrl, memberLabel };
        var pinned = expectedTarget; // every handoff reached must name this member; first seen when none is given
        Result<AccountHandoff> Checked(Result<AccountHandoff> result)
        {
            if (result.IsFailure) return result;
            pinned ??= result.Value!.TargetUserId;
            return Guid.TryParse(result.Value!.TargetUserId, out var seen) && Guid.TryParse(pinned, out var want) && seen == want
                ? result : Result<AccountHandoff>.NotFound("That setup request is no longer valid. Start again.");
        }

        string? previous = null;
        AccountHandoff? last = null;
        if (requestId is not null)
        {
            if (!Guid.TryParse(requestId, out _)) return Result<AccountHandoff>.ValidationError("Invalid account request.");
            var existing = Checked(await ReadHandoffAsync(externalSubject, requestId, ct));
            if (existing.IsFailure || existing.Value!.Status == "approved") return existing; // approved is final
            if (!IsRestartable(existing.Value))
                return Checked(ValidateHandoff(NotConfiguredWhenRejected(await _node.PostAsync<AccountHandoff>(
                    $"{AccountPath(externalSubject)}/handoff/{Uri.EscapeDataString(requestId)}/resend", body,
                    $"ardanova-handoff:{externalSubject}:resend:{requestId}", ct)), requestId));
            previous = requestId;
            last = existing.Value;
        }

        // A pending operator_stub handoff reaches nobody and the node replays its key, so (once per call) it is restarted under an
        // hour-bucketed key: a node that starts emailing is not blocked until the stub expires. Not applied to QA subjects.
        var stubRestarted = false;
        string? stubKeySuffix = null;
        for (var step = 0; step < MaximumWalkSteps; step++)
        {
            var key = previous is null ? $"ardanova-handoff:{externalSubject}:first" : $"ardanova-handoff:{externalSubject}:after:{previous}{stubKeySuffix}";
            stubKeySuffix = null;
            var posted = NotConfiguredWhenRejected(await _node.PostAsync<AccountHandoff>($"{AccountPath(externalSubject)}/handoff", body, key, ct));
            // AZOA still holding the previous one open is a resume, not an error.
            if (posted.IsFailure && previous is not null && posted.Type == ResultType.Conflict)
                return Checked(await ReadHandoffAsync(externalSubject, previous, ct));
            posted = Checked(ValidateHandoff(posted, null));
            if (posted.IsFailure) return posted;
            if (posted.Value!.RequestId == previous)
                return Checked(await ReadHandoffAsync(externalSubject, previous, ct));
            // A replayed key returns its first answer, so confirm the current state before deciding.
            var current = Checked(await ReadHandoffAsync(externalSubject, posted.Value.RequestId, ct));
            if (current.IsFailure) return current;
            if (!IsRestartable(current.Value!))
            {
                var stub = restartStubDelivery && !stubRestarted
                    && current.Value!.Status == "pending" && current.Value.Delivery == "operator_stub";
                if (!stub) return current;
                stubRestarted = true;
                stubKeySuffix = $":stub{_clock.GetUtcNow().ToUnixTimeSeconds() / 3600}";
            }
            last = current.Value;
            previous = last!.RequestId;
        }
        // Bound reached: hand back the last handoff so the caller continues from its id on the next call.
        return Result<AccountHandoff>.Success(last!);
    }

    // This BFF composes both fields the node validates (the member's stored email, its own return URL), so an INVALID_REQUEST
    // here is a deployment fault (e.g. the return origin is not on the node's allowlist), never something the member can fix.
    private static Result<AccountHandoff> NotConfiguredWhenRejected(Result<AccountHandoff> posted)
        => posted.IsFailure && posted.Code == UpstreamFailureCodes.InvalidRequest
            && posted.Type is ResultType.BadRequest or ResultType.ValidationError
            ? Result<AccountHandoff>.Conflict("Account setup is not available yet. Try again later.")
                .WithCode(UpstreamFailureCodes.HandoffNotConfigured)
            : posted;

    // Restartable: AZOA reports declined, or the recorded deadline (plus leeway) passed while pending. Approved is final.
    private bool IsRestartable(AccountHandoff handoff)
        => handoff.Status == "declined"
            || (handoff.Status == "pending" && handoff.ExpiresAt + ExpiryLeeway <= _clock.GetUtcNow());

    public async Task<Result<AccountHandoff>> ReadHandoffAsync(string externalSubject, string requestId, CancellationToken ct)
    {
        if (!Guid.TryParse(requestId, out _)) return Result<AccountHandoff>.ValidationError("Invalid account request.");
        return ValidateHandoff(await _node.GetAsync<AccountHandoff>(
            $"{AccountPath(externalSubject)}/handoff/{Uri.EscapeDataString(requestId)}", ct), requestId);
    }

    /// <summary>Confirms the one-time code the member's browser carried back; the subject is the caller's own member id.</summary>
    public async Task<Result<bool>> ConfirmMemberLinkAsync(string externalSubject, string code, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(externalSubject) || string.IsNullOrEmpty(code))
            return Result<bool>.ValidationError("A member and a link code are required.");
        // A fresh key per call: the key never derives from the code, and a replay is resolved by reading the account, not by the key.
        return await _node.PostAsync<bool>(
            $"{AccountPath(externalSubject)}/link/confirm", new { code }, $"ardanova-link-confirm:{Guid.NewGuid():N}", ct);
    }

    /// <summary>The tenant's business verdict; an unknown source or a malformed body is a failure so no caller can read it as a pass.</summary>
    public async Task<Result<AzoaBusinessVerification>> GetBusinessVerificationAsync(CancellationToken ct = default)
    {
        var transport = ResolveCustodyTransport();
        if (transport is null)
            return Result<AzoaBusinessVerification>.Failure("The business verification could not be read.")
                .WithCode(UpstreamFailureCodes.TransportNotConfigured);
        if (!AzoaNodeRoutePolicy.IsBusinessVerificationPath(BusinessVerificationPath))
            return Result<AzoaBusinessVerification>.Forbidden("The AZOA custody credential is restricted to tenant custody endpoints.")
                .WithCode(UpstreamFailureCodes.RouteNotAllowed);

        var result = await AzoaNodeClient.SendAsync<System.Text.Json.JsonElement>(
            transport, _logger, new HttpRequestMessage(HttpMethod.Get, BusinessVerificationPath), ct);
        if (result.IsFailure)
            return MapFailure<System.Text.Json.JsonElement, AzoaBusinessVerification>(result);
        return AzoaVerificationReader.ParseBusiness(result.Value) is { } business
            ? Result<AzoaBusinessVerification>.Success(business)
            : Result<AzoaBusinessVerification>.Conflict("AZOA returned an unrecognised business verification.");
    }

    private const string BusinessVerificationPath = "/api/tenant/business-verification";

    private static Result<AccountHandoff> ValidateHandoff(Result<AccountHandoff> result, string? requestId)
    {
        if (result.IsFailure) return result;
        var value = result.Value;
        return value is not null && Guid.TryParse(value.RequestId, out _)
            && Guid.TryParse(value.TargetUserId, out _) && (requestId is null || value.RequestId == requestId)
            && value.Ownership is "custodial" or "claimed"
            && value.Status is "pending" or "approving" or "approved" or "declined"
            && value.Delivery is "operator_stub" or "email"
            ? result : Result<AccountHandoff>.Conflict("The account request could not be confirmed.");
    }

    private static Result<AzoaCustodialAccountStatus> MapStatus(Result<StatusWire> result, AzoaCustodialAccountBinding binding)
    {
        if (result.IsFailure)
            return MapFailure<StatusWire, AzoaCustodialAccountStatus>(result);

        var value = result.Value!;
        if (value.Ownership is not (null or "custodial" or "claimed")
            || value.Consent is not (null or "granted" or "none"))
            return Result<AzoaCustodialAccountStatus>.Conflict("The account permission state was not recognized.");

        // Absent or null is "no verdict"; present but unreadable or from an unknown source is refused outright (deny by default).
        if (!AzoaVerificationReader.TryParseIdentity(value.Verification, out var verification))
            return Result<AzoaCustodialAccountStatus>.Conflict("AZOA returned an unrecognised verification verdict.");

        var claimed = value.Ownership == "claimed";
        if (claimed && value.Consent is not ("granted" or "none"))
            return Result<AzoaCustodialAccountStatus>.Conflict("The claimed account permission was missing.");
        var scopes = value.ConsentScopes ?? [];
        var minimal = claimed && !scopes.Contains("kyc:read", StringComparer.Ordinal);
        if (minimal)
        {
            if (value.Ready || value.KycStatus is not (null or "Unknown")
                || value.TenantId is not null || value.ExternalSubject is not null || value.AvatarId is not null
                || value.WalletId is not null || value.WalletAddress is not null)
                return Result<AzoaCustodialAccountStatus>.Conflict("The restricted account status was inconsistent.");
            return Result<AzoaCustodialAccountStatus>.Success(new(
                binding.TenantId, binding.ArdaNovaUserId, null, null, null, AzoaKycStatus.Unknown,
                false, false, false, false, "Your permission is needed to read this account.",
                Ownership: "claimed", Consent: value.Consent ?? "none", ConsentScopes: scopes,
                ConsentExpiresAt: value.ConsentExpiresAt, IsMinimal: true));
        }
        var externalSubject = value.ExternalSubject ?? value.ArdaNovaUserId;
        if (!TryParseKycStatus(value.KycStatus, out var status)
            || string.IsNullOrWhiteSpace(value.TenantId)
            || string.IsNullOrWhiteSpace(externalSubject))
        {
            return Result<AzoaCustodialAccountStatus>.Conflict(
                "AZOA returned an invalid custodial account binding or KYC state.");
        }

        return Result<AzoaCustodialAccountStatus>.Success(new(
            value.TenantId,
            externalSubject,
            value.AvatarId,
            value.WalletId,
            value.WalletAddress,
            status,
            value.IdentityReady,
            value.KycReady,
            value.WalletReady,
            value.Ready,
            value.UnavailableReason,
            value.ReviewDueAt,
            value.Ownership ?? "custodial", value.Consent ?? "granted", scopes, value.ConsentExpiresAt,
            Verification: verification));
    }

    private static bool TryParseKycStatus(string? value, out AzoaKycStatus status)
        => Enum.TryParse(value, ignoreCase: false, out status)
            && Enum.IsDefined(status);

    private static string AccountPath(string externalSubject)
        => $"/api/tenant/custodial-accounts/{Uri.EscapeDataString(externalSubject)}";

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

    private sealed record RelinquishWire(int RevokedCount, DateTimeOffset RelinquishedAt);

    private sealed record CapabilitiesWire
    {
        public bool Enabled { get; init; }
        public string? WalletChain { get; init; }
        public string? CustodyMode { get; init; }
        public bool CustodyAvailable { get; init; }
        public bool BlockchainProviderAvailable { get; init; }
        public string? KycProvider { get; init; }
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

    private sealed record StatusWire
    {
        public string? Ownership { get; init; }
        public string? Consent { get; init; }
        public string[]? ConsentScopes { get; init; }
        public DateTimeOffset? ConsentExpiresAt { get; init; }
        public string? TenantId { get; init; }
        public string? ExternalSubject { get; init; }
        [JsonPropertyName("ardanovaUserId")]
        public string? ArdaNovaUserId { get; init; }
        // AZOA renamed this wire field avatarId -> userId (D28). Pinned
        // explicitly: without it, System.Text.Json's case-insensitive match
        // silently yields null instead of throwing, which reads downstream as
        // "identity not ready" and fail-closes every value action.
        [JsonPropertyName("userId")]
        public string? AvatarId { get; init; }
        public string? WalletId { get; init; }
        public string? WalletAddress { get; init; }
        public string? KycStatus { get; init; }
        public bool IdentityReady { get; init; }
        public bool KycReady { get; init; }
        public bool WalletReady { get; init; }
        public bool Ready { get; init; }
        public string? UnavailableReason { get; init; }

        /// <summary>Null unless KycStatus is UnderReview; when the operator's decision is due.</summary>
        public DateTimeOffset? ReviewDueAt { get; init; }

        /// <summary>The node's verdict with provenance, kept raw so a malformed block is refused by <see cref="AzoaVerificationReader"/> instead of throwing.</summary>
        public System.Text.Json.JsonElement? Verification { get; init; }
    }

    private sealed record KycSessionWire
    {
        public string? Provider { get; init; }
        public bool HostedVerification { get; init; }
        public bool AcceptsDocumentReferences { get; init; }
        public bool DevelopmentSimulation { get; init; }
        public string? VerificationUrl { get; init; }
        public DateTime? ExpiresAt { get; init; }
        public string? Instructions { get; init; }
    }

}

/// <summary>What withdrawing the standing provisioning permission actually did at the node.</summary>
/// <param name="Revoked">The permission is no longer in force - true even when it already was not.</param>
/// <param name="RevokedAt">When THIS call ended it; null when there was nothing left to end.</param>
/// <param name="PermissionsWithdrawn">How many live grants this call ended; zero is a success, not a failure.</param>
public sealed record AzoaConsentRevocation(
    bool Revoked,
    DateTimeOffset? RevokedAt,
    int PermissionsWithdrawn);

/// <summary>
/// The withdrawal half of the custody boundary: a person's standing right to take back the
/// permission that provisioning implied. It is a separate port on purpose - only the ENABLED
/// custody gateway implements it, so with custody switched off the answer is an honest refusal
/// rather than a silent success that would leave a live grant standing at the node.
/// </summary>
public interface IAzoaConsentRevocationGateway
{
    bool CanRevokeConsent => true;

    Task<Result<AzoaConsentRevocation>> RevokeProvisionedConsentAsync(
        string ardaNovaUserId,
        CancellationToken ct = default);

    Task<Result<AzoaConsentRevocation>> RevokeClaimedConsentAsync(string userId, CancellationToken ct = default)
        => Task.FromResult(Result<AzoaConsentRevocation>.Conflict("Account permission could not be withdrawn."));
}
