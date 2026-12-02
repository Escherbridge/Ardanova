namespace ArdaNova.Application.Services.Implementations;

using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using Microsoft.Extensions.Logging;

/// <inheritdoc/>
public sealed class AzoaValueEligibilityService : IAzoaValueEligibilityService
{
    private readonly IAzoaCustodialAccountService _custodialAccountService;
    private readonly ILogger<AzoaValueEligibilityService> _logger;
    private readonly IAzoaVerificationPosture _posture;

    // The posture is required, never optional: a gate that cannot tell practice from real money must not open.
    public AzoaValueEligibilityService(
        IAzoaCustodialAccountService custodialAccountService,
        IAzoaVerificationPosture posture,
        ILogger<AzoaValueEligibilityService> logger)
    {
        _custodialAccountService = custodialAccountService;
        _posture = posture ?? throw new ArgumentNullException(nameof(posture));
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task<Result<AzoaCustodialAccountStatusDto>> RequireReadyAsync(
        string userId,
        string action,
        CancellationToken ct = default)
    {
        // A missing subject is its own refusal. The gate is never skipped just because
        // the caller does not happen to know who the action is for.
        if (string.IsNullOrWhiteSpace(userId))
        {
            _logger.LogWarning(
                "Value-action eligibility for {ValueAction} was requested without a subject; refused.",
                action);
            return Result<AzoaCustodialAccountStatusDto>.Forbidden(ValueEligibilityMessages.SubjectUnknown);
        }

        Result<AzoaCustodialAccountStatusDto> statusResult;
        try
        {
            statusResult = await _custodialAccountService.GetStatusAsync(userId, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Unconfirmable(userId, action, exception.GetType().Name, exception);
        }

        // The account was never read, so nothing at all is known about this person's setup.
        if (statusResult.IsFailure || statusResult.Value is null)
            return Unconfirmable(userId, action, statusResult.Error ?? "no account status was returned", null);

        var status = statusResult.Value;

        if (status.Ownership == "claimed" && (status.Consent != "granted"
            || status.ConsentExpiresAt is { } expires && expires <= DateTimeOffset.UtcNow
            || !status.ConsentScopes.Contains("kyc:read", StringComparer.Ordinal)))
            return Result<AzoaCustodialAccountStatusDto>.Forbidden("Your account permission needs to be renewed before this action.")
                .WithCode("CONSENT_REQUIRED");

        // The node itself reported it cannot provide the account. That is a platform state;
        // telling this person to finish setup would be both false and unactionable. It is
        // checked FIRST: when the node cannot answer, nothing else it said is worth reading.
        if (!string.IsNullOrWhiteSpace(status.UnavailableReason))
            return Unconfirmable(userId, action, status.UnavailableReason, null);

        // Setup is done and a person still owes this account a decision. Neither of the other
        // two refusals is true here: "try again shortly" is false because a human review is
        // not transient, and "complete your account setup" is false because there is nothing
        // left for them to complete. The allow/deny answer is unchanged - IsReadyForValueAction
        // already refuses any status that is not Approved - so this only replaces the words.
        if (status.KycStatus == AzoaKycStatus.UnderReview)
        {
            _logger.LogInformation(
                "Value-action eligibility for {ValueAction} is held pending review for user {UserId}; due {ReviewDueAt}.",
                action,
                userId,
                status.ReviewDueAt);

            return Result<AzoaCustodialAccountStatusDto>.Forbidden(
                ValueEligibilityMessages.UnderReview(status.ReviewDueAt));
        }

        // An operator attestation is a testing tool: it stands only where nothing has real value. Checked BEFORE readiness so a
        // member whose attestation the node already dropped is told why, not asked to redo setup.
        var practice = new Lazy<Task<bool>>(() => IsPracticeEconomyAsync(ct));
        if (status.IsTestVerification && !await practice.Value)
        {
            return Result<AzoaCustodialAccountStatusDto>.Forbidden(ValueEligibilityMessages.TestVerification)
                .WithCode(UpstreamFailureCodes.TestVerification);
        }

        if (!IsReadyForValueAction(status))
        {
            return Result<AzoaCustodialAccountStatusDto>.Forbidden(
                ValueEligibilityMessages.SetupIncomplete(action));
        }

        // Outside practice only a vendor verdict passes: a ready status that carries no provenance cannot be told from a test one.
        // (In a practice economy an older node's missing block stays acceptable; a not-ready one was refused above.)
        if (!await practice.Value && status.VerificationSource != AzoaCustodialAccountService.WireSource(AzoaVerificationSource.Vendor))
            return Unconfirmable(userId, action, "the verification provenance was missing", null);

        // The tenant's own business verdict gets the same rule; in a practice economy nothing is read, so nothing changes there.
        if (!await practice.Value)
        {
            Result<AzoaBusinessVerification> business;
            try
            {
                business = await _custodialAccountService.GetBusinessVerificationAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                return Unconfirmable(userId, action, exception.GetType().Name, exception);
            }

            if (business.IsFailure || business.Value is null)
                return Unconfirmable(userId, action, business.Error ?? "no business verification was returned", null);

            // The business must itself be verified, approved and unexpired before its provenance is even looked at.
            if (!business.Value.Verified
                || !string.Equals(business.Value.Status, "APPROVED", StringComparison.Ordinal)
                || business.Value.ExpiresAt is { } lapses && lapses <= DateTimeOffset.UtcNow)
            {
                return Result<AzoaCustodialAccountStatusDto>.Forbidden(ValueEligibilityMessages.BusinessNotVerified)
                    .WithCode(UpstreamFailureCodes.KybRequired);
            }

            if (business.Value.Source == AzoaVerificationSource.OperatorAttested)
            {
                return Result<AzoaCustodialAccountStatusDto>.Forbidden(ValueEligibilityMessages.TestBusinessVerification)
                    .WithCode(UpstreamFailureCodes.TestVerification);
            }
        }

        return Result<AzoaCustodialAccountStatusDto>.Success(status);
    }

    /// <summary>Practice only when the economy says so; an unreadable posture is not practice.</summary>
    private async Task<bool> IsPracticeEconomyAsync(CancellationToken ct)
    {
        try
        {
            return await _posture.IsPracticeEconomyAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "The economy posture could not be read; treating it as not practice.");
            return false;
        }
    }

    /// <summary>One readiness rule for every participant: funder, owner, assignee and beneficiary alike.</summary>
    /// <remarks>
    /// Every signal is REQUIRED, never conditional. A guard of the shape
    /// <c>avatarId.HasValue &amp;&amp; avatarId == expected</c> skips itself when the value is
    /// absent, which is the fail-open shape this codebase has shipped repeatedly: a missing
    /// avatar becomes a pass rather than a refusal. Here a blank avatar id fails the
    /// predicate outright.
    /// </remarks>
    private static bool IsReadyForValueAction(AzoaCustodialAccountStatusDto status)
        => status.Ready
           && status.IdentityReady
           && !string.IsNullOrWhiteSpace(status.AvatarId)
           && status.KycReady
           && status.KycStatus == AzoaKycStatus.Approved
           && status.WalletReady
           && !string.IsNullOrWhiteSpace(status.WalletId)
           && !string.IsNullOrWhiteSpace(status.WalletAddress);

    /// <summary>Fails closed on an unreadable account while keeping the provider diagnostic out of the person's message.</summary>
    private Result<AzoaCustodialAccountStatusDto> Unconfirmable(
        string userId,
        string action,
        string diagnostic,
        Exception? exception)
    {
        _logger.LogWarning(
            exception,
            "Value-action eligibility for {ValueAction} could not be confirmed for user {UserId}: {Diagnostic}",
            action,
            userId,
            diagnostic);

        return Result<AzoaCustodialAccountStatusDto>.Conflict(ValueEligibilityMessages.ServiceUnavailable);
    }
}
