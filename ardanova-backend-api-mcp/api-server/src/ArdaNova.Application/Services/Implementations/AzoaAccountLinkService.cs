namespace ArdaNova.Application.Services.Implementations;

using System.Data.Common;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

/// <summary>
/// Finishes a link between a member and an AZOA account they already own. The code comes from the member's own
/// browser; the subject sent to the node is ALWAYS the signed-in member's id (see Implementations/AGENTS.md).
/// </summary>
public sealed class AzoaAccountLinkService(
    IRepository<User> users,
    IUnitOfWork unitOfWork,
    IAzoaCustodialAccountGateway custody,
    IAzoaCustodialAccountService accounts,
    IConfiguration configuration) : IAzoaAccountLinkService
{
    private const int MaximumCodeLength = 256;

    public async Task<Result<AccountLinkOutcome>> ConfirmAsync(string userId, string? code, CancellationToken ct = default)
    {
        // Same switch and fail-closed parse as the handoff: only a literal true.
        if (!(bool.TryParse(configuration["Azoa:ClaimInvites:Enabled"], out var on) && on) || custody is not IAzoaMemberLinkGateway node)
            return Refuse(ResultType.Conflict, AccountLinkCodes.Unavailable);
        if (string.IsNullOrWhiteSpace(userId))
            return Refuse(ResultType.Unauthorized, AccountLinkCodes.Unauthenticated);
        if (!IsPlausibleCode(code))
            return Refuse(ResultType.ValidationError, AccountLinkCodes.CodeInvalid);

        var user = await users.GetByIdAsync(userId, ct);
        if (user is null)
            return Refuse(ResultType.Unauthorized, AccountLinkCodes.Unauthenticated);
        // The same availability rule as the handoff: a link code held while the path is unavailable ends with a truthful sentence.
        var offer = await HandoffAvailability.OfferAsync(configuration, custody, user, ct);
        if (offer == HandoffOffer.Unknown) return Refuse(ResultType.Conflict, AccountLinkCodes.Unconfirmed);
        if (offer == HandoffOffer.Closed) return Refuse(ResultType.Conflict, AccountLinkCodes.Unavailable);
        if (user.emailVerified is null)
            return Refuse(ResultType.Forbidden, AccountLinkCodes.SetupRequired);
        var binding = AzoaCustodialAccountService.BindingFor(configuration["Azoa:TenantId"], user.id);
        if (binding is null)
            return Refuse(ResultType.Conflict, AccountLinkCodes.Unavailable);

        // Where the node stands for THIS member before anything is sent: a replay, or the child a bound avatar may still name.
        var before = await custody.GetStatusAsync(binding, ct);
        if (before.IsFailure || before.Value is null)
            return before.Type == ResultType.NotFound
                ? Refuse(ResultType.Conflict, AccountLinkCodes.CodeInvalid)
                : Refuse(ResultType.Conflict, AccountLinkCodes.Unconfirmed);
        var known = before.Value;
        if (!IsThisMember(known, binding, user.id))
            return Refuse(ResultType.Conflict, AccountLinkCodes.Unconfirmed);

        if (IsLinked(known))
            return await BindAsync(user, known, alreadyLinked: true, ct);

        // A member tied to some other account is refused BEFORE the node links, so the node never links what ArdaNova cannot bind.
        if (!string.IsNullOrWhiteSpace(user.azoaAvatarId)
            && !string.Equals(user.azoaAvatarId, known.AvatarId, StringComparison.Ordinal))
            return Refuse(ResultType.Conflict, AccountLinkCodes.BindingMismatch);

        var confirmed = await node.ConfirmMemberLinkAsync(user.id, code!, ct);
        if (confirmed.IsFailure || !confirmed.Value)
            return MapNodeRefusal(confirmed);

        var after = await custody.GetStatusAsync(binding, ct);
        if (after.IsFailure || after.Value is null || !IsThisMember(after.Value, binding, user.id) || !IsLinked(after.Value))
            return Refuse(ResultType.Conflict, AccountLinkCodes.Unconfirmed);
        return await BindAsync(user, after.Value, alreadyLinked: false, ct);
    }

    // Linked = the node says the member owns the account and shows an id for it (the person's own, with kyc:read granted).
    private static bool IsLinked(AzoaCustodialAccountStatus status)
        => status is { Ownership: "claimed", IsMinimal: false } && Guid.TryParse(status.AvatarId, out _);

    private static bool IsThisMember(AzoaCustodialAccountStatus status, AzoaCustodialAccountBinding binding, string userId)
        => (status.IsMinimal
                || (string.Equals(status.TenantId, binding.TenantId, StringComparison.Ordinal)
                    && string.Equals(status.ArdaNovaUserId, userId, StringComparison.Ordinal)));

    private async Task<Result<AccountLinkOutcome>> BindAsync(
        User user, AzoaCustodialAccountStatus linked, bool alreadyLinked, CancellationToken ct)
    {
        var avatar = linked.AvatarId!;
        var bound = user.azoaAvatarId;
        if (string.IsNullOrWhiteSpace(bound))
            user.azoaAvatarId = avatar;
        else if (!string.Equals(bound, avatar, StringComparison.Ordinal))
        {
            // The node says THIS member's subject is linked to `avatar`, and ArdaNova only ever binds ids the node returned for that
            // subject, so any other bound id is the retired child (also on a retry after a half-finished link). Binding is idempotent.
            user.azoaAvatarId = avatar;
            user.azoaWalletId = null;
            user.azoaWalletAddress = null;
        }

        if (!string.Equals(bound, user.azoaAvatarId, StringComparison.Ordinal))
        {
            user.updatedAt = DateTime.UtcNow;
            await users.UpdateAsync(user, ct);
            try
            {
                await unitOfWork.SaveChangesAsync(ct);
            }
            catch (DbUpdateException failure) when (failure.InnerException is DbException { SqlState: "23505" })
            {
                // The unique index on azoaAvatarId: another member already holds this account.
                return Refuse(ResultType.Conflict, AccountLinkCodes.AccountAlreadyLinked);
            }
            catch (DbUpdateException)
            {
                // Any other save failure: the node is linked, ArdaNova is not bound yet; the same code again finishes it.
                return Refuse(ResultType.Conflict, AccountLinkCodes.Unconfirmed);
            }
        }

        // Project the verdict and wallet onto the member now; a failed read is not a failed link, the next status read does it.
        var status = await accounts.GetStatusAsync(user.id, ct);
        return Result<AccountLinkOutcome>.Success(new AccountLinkOutcome(true, alreadyLinked, status.IsSuccess ? status.Value : null));
    }

    private static Result<AccountLinkOutcome> MapNodeRefusal(Result<bool> refusal)
    {
        var upstream = refusal.Code?.Trim().ToUpperInvariant();
        if (refusal.Code == UpstreamFailureCodes.UpstreamRateLimited)
            return Refuse(ResultType.Conflict, AccountLinkCodes.Busy);
        var known = upstream switch
        {
            "LINK_CODE_INVALID" => AccountLinkCodes.CodeInvalid,
            "CUSTODIAL_STATE_PRESENT" => AccountLinkCodes.CustodialStatePresent,
            "OPERATOR_NOT_LINKABLE" => AccountLinkCodes.OperatorNotLinkable,
            "SUBJECT_ALREADY_LINKED" => AccountLinkCodes.SubjectAlreadyLinked,
            "ACCOUNT_ALREADY_LINKED" => AccountLinkCodes.AccountAlreadyLinked,
            "ACCOUNT_NOT_LINKABLE" => AccountLinkCodes.AccountNotLinkable,
            "HANDOFF_EXPIRED" or "HANDOFF_TOO_OLD" or "HANDOFF_NOT_PENDING" or "REAUTH_REQUIRED" or "LINK_CONFLICT" => AccountLinkCodes.Expired,
            _ => null,
        };
        if (known is not null)
            return Refuse(ResultType.Conflict, known);
        // A refusal the node made in words we do not know is a refusal; anything else (timeout, transport, 5xx) is unconfirmed.
        return refusal.Type is ResultType.Conflict or ResultType.Forbidden or ResultType.BadRequest or ResultType.ValidationError
            && !string.IsNullOrWhiteSpace(upstream)
            ? Refuse(ResultType.Conflict, AccountLinkCodes.Refused)
            : Refuse(ResultType.Conflict, AccountLinkCodes.Unconfirmed);
    }

    private static bool IsPlausibleCode(string? code)
        => !string.IsNullOrEmpty(code) && code.Length <= MaximumCodeLength
            && !code.Any(character => char.IsWhiteSpace(character) || char.IsControl(character));

    private static Result<AccountLinkOutcome> Refuse(ResultType type, string code)
    {
        var sentence = AccountLinkCodes.SentenceFor(code);
        Result<AccountLinkOutcome> result = type switch
        {
            ResultType.Unauthorized => Result<AccountLinkOutcome>.Unauthorized(sentence),
            ResultType.Forbidden => Result<AccountLinkOutcome>.Forbidden(sentence),
            ResultType.ValidationError => Result<AccountLinkOutcome>.ValidationError(sentence),
            _ => Result<AccountLinkOutcome>.Conflict(sentence),
        };
        return result.WithCode(code);
    }
}
