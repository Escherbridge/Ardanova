namespace ArdaNova.Application.Services.Implementations;

using System.Net.Mail;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

public sealed class AzoaAccountHandoffService(IRepository<User> users, IAzoaCustodialAccountGateway custody,
    IConfiguration configuration, ILogger<AzoaAccountHandoffService>? logger = null) : IAzoaAccountHandoffService
{
    private static int _warnedAboutShortPrefixes;

    private void WarnOnceAboutShortPrefixes()
    {
        var rejected = HandoffAvailability.RejectedPrefixCount(configuration);
        if (rejected > 0 && Interlocked.Exchange(ref _warnedAboutShortPrefixes, 1) == 0)
            logger?.LogWarning("{Key} ignored {Count} entries shorter than {Minimum} characters.",
                HandoffAvailability.OperatorStubPrefixesKey, rejected, ArdaNova.Application.Settings.DirectoryOptions.MinimumPrefixLength);
    }

    // Closed: the usual conflict. Unknown: a failed node read, so the caller says "try again" instead of "not available".
    private static Result<T> Refusal<T>(HandoffOffer offer)
        => offer == HandoffOffer.Unknown
            ? Result<T>.Failure(HandoffAvailability.CouldNotCheck)
            : Result<T>.Conflict(HandoffAvailability.Unavailable);

    public async Task<Result<AccountHandoff>> BeginAsync(string userId, string? requestId, CancellationToken ct = default)
    {
        if (!HandoffAvailability.Enabled(configuration) || custody is not IAzoaAccountHandoffGateway gateway)
            return Result<AccountHandoff>.Conflict(HandoffAvailability.Unavailable);
        if (requestId is not null && !Guid.TryParse(requestId, out _))
            return Result<AccountHandoff>.ValidationError("Use the account request that was sent to your email.");
        var user = await users.GetByIdAsync(userId, ct);
        if (user is null || !MailAddress.TryCreate(user.email, out var email) || email.Address != user.email)
            return Result<AccountHandoff>.Forbidden("Sign in with your verified account before continuing.");
        WarnOnceAboutShortPrefixes();
        var offer = await HandoffAvailability.OfferAsync(configuration, custody, user, ct);
        if (offer != HandoffOffer.Open) return Refusal<AccountHandoff>(offer);
        if (SetupStepFor(user) is { } step)
            return Result<AccountHandoff>.Forbidden(step.Sentence).WithCode(UpstreamFailureCodes.SetupRequired);
        if (!Uri.TryCreate(configuration["NEXTJS_URL"], UriKind.Absolute, out var origin)
            || (origin.Scheme != Uri.UriSchemeHttps && !(origin.Scheme == Uri.UriSchemeHttp && origin.IsLoopback
                && string.Equals(configuration["Azoa:AllowInsecureDevVerificationUrl"], "true", StringComparison.OrdinalIgnoreCase)))
            || !string.IsNullOrEmpty(origin.UserInfo)
            || origin.AbsolutePath != "/" || !string.IsNullOrEmpty(origin.Query) || !string.IsNullOrEmpty(origin.Fragment))
            return Result<AccountHandoff>.Conflict("The secure account return address is not configured.");
        // A member with no AZOA account bound yet begins too: the child is provisioned here and the node page offers "claim" or "I already have an account".
        var target = await ExpectedTargetAsync(user, create: true, ct);
        if (target.IsFailure)
            return target.Type == ResultType.NotFound
                ? Result<AccountHandoff>.NotFound(target.Error!)
                : Result<AccountHandoff>.Conflict(target.Error!).WithCode(target.Code);
        Result<AccountHandoff> result;
        if (gateway is IAzoaTargetedHandoffGateway targeted)
            result = await targeted.BeginHandoffAsync(userId, email.Address,
                new Uri(origin, "/portfolio/withdraw").AbsoluteUri, requestId, target.Value!, AzoaMemberLabel.From(user.name),
                !HandoffAvailability.IsOperatorStubSubject(configuration, userId), ct);
        else
        {
            if (requestId is not null)
            {
                // A reference must belong to this member before anything is sent against it.
                var owned = CheckTarget(await gateway.ReadHandoffAsync(userId, requestId, ct), target.Value!);
                if (owned.IsFailure) return owned;
            }
            result = await gateway.BeginHandoffAsync(userId, email.Address,
                new Uri(origin, "/portfolio/withdraw").AbsoluteUri, requestId, ct);
        }
        return Undeliverable(CheckTarget(result, target.Value!), userId);
    }

    // The node says nothing reaches the member (operator_stub): never show a request they cannot complete, except for a QA subject.
    private Result<AccountHandoff> Undeliverable(Result<AccountHandoff> result, string userId)
        => result.IsSuccess && result.Value?.Delivery == "operator_stub"
            && !HandoffAvailability.IsOperatorStubSubject(configuration, userId)
            ? Result<AccountHandoff>.Conflict(HandoffAvailability.Unavailable)
            : result;

    // The node account every handoff of this member must name: the bound one, else the member's own provisioned child.
    private async Task<Result<string>> ExpectedTargetAsync(User user, bool create, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(user.azoaAvatarId))
            return Result<string>.Success(user.azoaAvatarId);
        var binding = AzoaCustodialAccountService.BindingFor(configuration["Azoa:TenantId"], user.id);
        if (binding is null)
            return Result<string>.Conflict("Account handoff is not available on this deployment.");
        var read = create ? await custody.EnsureAsync(binding, ct) : await custody.GetStatusAsync(binding, ct);
        if (read.IsFailure)
            return read.Type == ResultType.NotFound
                ? Result<string>.NotFound("That account could not be found.")
                : Result<string>.Conflict("We could not prepare your account just now. Try again shortly.").WithCode(read.Code);
        var status = read.Value!;
        return !status.IsMinimal && Guid.TryParse(status.AvatarId, out _)
            && string.Equals(status.TenantId, binding.TenantId, StringComparison.Ordinal)
            && string.Equals(status.ArdaNovaUserId, user.id, StringComparison.Ordinal)
            ? Result<string>.Success(status.AvatarId!)
            : Result<string>.Conflict("We could not prepare your account just now. Try again shortly.");
    }

    public async Task<Result<AccountHandoffEligibility>> GetEligibilityAsync(string userId, CancellationToken ct = default)
    {
        // Not a failure: the page reads this to decide whether to offer the path at all.
        if (!HandoffAvailability.Enabled(configuration) || custody is not IAzoaAccountHandoffGateway)
            return Result<AccountHandoffEligibility>.Success(new(false, null, false));
        var user = await users.GetByIdAsync(userId, ct);
        if (user is null) return Result<AccountHandoffEligibility>.NotFound("That account could not be found.");
        WarnOnceAboutShortPrefixes();
        var offer = await HandoffAvailability.OfferAsync(configuration, custody, user, ct);
        if (offer == HandoffOffer.Unknown) return Refusal<AccountHandoffEligibility>(offer);
        if (offer == HandoffOffer.Closed) return Result<AccountHandoffEligibility>.Success(new(false, null, false));
        var step = SetupStepFor(user);
        return Result<AccountHandoffEligibility>.Success(new(step is null, step?.Name, true));
    }

    // One predicate for begin and the eligibility read, so the page's button never disagrees with enforcement.
    // An unbound member is eligible: begin provisions their account (or they connect an existing one), so only the email is a setup step.
    private static (string Name, string Sentence)? SetupStepFor(User user)
        => user.emailVerified is null
            ? (AccountHandoffEligibility.EmailStep, "Your email address isn't verified. Contact support to have it verified.")
            : null;

    public async Task<Result<AccountHandoff>> ReadAsync(string userId, string requestId, CancellationToken ct = default)
    {
        if (!HandoffAvailability.Enabled(configuration) || custody is not IAzoaAccountHandoffGateway gateway)
            return Result<AccountHandoff>.Conflict(HandoffAvailability.Unavailable);
        if (!Guid.TryParse(requestId, out _))
            return Result<AccountHandoff>.ValidationError("Use a valid account request.");
        var user = await users.GetByIdAsync(userId, ct);
        if (user is null)
            return Result<AccountHandoff>.NotFound("That account could not be found.");
        var offer = await HandoffAvailability.OfferAsync(configuration, custody, user, ct);
        if (offer != HandoffOffer.Open) return Refusal<AccountHandoff>(offer);
        var target = await ExpectedTargetAsync(user, create: false, ct);
        if (target.IsFailure)
            return target.Type == ResultType.NotFound
                ? Result<AccountHandoff>.NotFound(target.Error!)
                : Result<AccountHandoff>.Conflict(target.Error!).WithCode(target.Code);
        return Undeliverable(CheckTarget(await gateway.ReadHandoffAsync(userId, requestId, ct), target.Value!), userId);
    }

    private static Result<AccountHandoff> CheckTarget(Result<AccountHandoff> result, string target)
        => result.IsSuccess && (!Guid.TryParse(result.Value?.TargetUserId, out var returned)
            || !Guid.TryParse(target, out var expected) || returned != expected)
            ? Result<AccountHandoff>.NotFound("That setup request is no longer valid. Start again.") : result; // 404: the page drops its saved reference
}

/// <summary>A handoff gateway that checks every handoff it reaches against the member's expected target.</summary>
public interface IAzoaTargetedHandoffGateway : IAzoaAccountHandoffGateway
{
    /// <param name="restartStubDelivery">True when a pending operator_stub handoff (nothing reaches the member) may be restarted, so a node that later emails is not blocked by a replayed stub.</param>
    Task<Result<AccountHandoff>> BeginHandoffAsync(string externalSubject, string email, string returnUrl,
        string? requestId, string? expectedTarget, string? memberLabel, bool restartStubDelivery, CancellationToken ct);
}

/// <summary>The optional plain-text label the node shows the person ("member label"): at most 80 safe characters, or none.</summary>
public static class AzoaMemberLabel
{
    public const int MaximumLength = 80;

    public static string? From(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName)) return null;
        var kept = new System.Text.StringBuilder();
        foreach (var character in displayName)
        {
            if (char.IsLetterOrDigit(character) || char.IsSurrogate(character)) kept.Append(character);
            else if (char.IsWhiteSpace(character) || character is '.' or '\'' or '-' or '_' or ',') kept.Append(char.IsWhiteSpace(character) ? ' ' : character);
        }

        var collapsed = string.Join(' ', kept.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (collapsed.Length > MaximumLength)
        {
            collapsed = collapsed[..MaximumLength];
            if (char.IsHighSurrogate(collapsed[^1])) collapsed = collapsed[..^1];
            collapsed = collapsed.TrimEnd();
        }

        return collapsed.Length == 0 ? null : collapsed;
    }
}
