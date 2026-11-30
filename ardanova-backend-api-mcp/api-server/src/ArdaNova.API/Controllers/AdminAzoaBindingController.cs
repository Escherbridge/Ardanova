namespace ArdaNova.API.Controllers;

using System.Security.Claims;
using ArdaNova.API.Middleware;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// Operator-only recovery for ArdaNova's local AZOA binding. AZOA is the single writer of
/// verificationLevel and the source of azoaAvatarId/azoaWalletId/azoaWalletAddress, but a node
/// rebuild (dev volume wipe) invalidates those pointers on AZOA's side while
/// `[Index(nameof(azoaAvatarId), IsUnique = true)]` on User keeps enforcing the stale one, so
/// every affected user's next EnsureAsync Conflicts against StableReferenceError forever. This
/// unbinds locally so AZOA can re-provision a fresh binding on the next call.
/// </summary>
[ApiController]
[Route("api/admin/azoa-binding")]
[Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
[Authorize(Policy = AuthorizationPolicies.AdminApiKey)]
public sealed class AdminAzoaBindingController : ControllerBase
{
    private const int MaximumReasonLength = 1000;

    private readonly IRepository<User> _users;
    private readonly IRepository<EconomicSettlement> _settlements;
    private readonly IRepository<TokenAllocation> _allocations;
    private readonly IRepository<PayoutRequest> _payouts;
    private readonly IRepository<FundingIntent> _fundingIntents;
    private readonly IRepository<TaskEscrow> _escrows;
    private readonly IRepository<PayoutSaleQuote> _saleQuotes;
    private readonly IRepository<PayoutSaleVoid> _saleVoids;
    private readonly ArdaNovaDbContext? _context;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<AdminAzoaBindingController> _logger;

    public AdminAzoaBindingController(
        IRepository<User> users,
        IRepository<EconomicSettlement> settlements,
        IRepository<TokenAllocation> allocations,
        IRepository<PayoutRequest> payouts,
        IRepository<FundingIntent> fundingIntents,
        IRepository<TaskEscrow> escrows,
        IRepository<PayoutSaleQuote> saleQuotes,
        IRepository<PayoutSaleVoid> saleVoids,
        IUnitOfWork unitOfWork,
        ILogger<AdminAzoaBindingController> logger,
        ArdaNovaDbContext? context = null)
    {
        _fundingIntents = fundingIntents;
        _escrows = escrows;
        _saleQuotes = saleQuotes;
        _saleVoids = saleVoids;
        _context = context;
        _users = users;
        _settlements = settlements;
        _allocations = allocations;
        _payouts = payouts;
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    /// <summary>Current local AZOA binding for one user (looked up by id or email), so an operator can confirm before unbinding.</summary>
    [HttpGet("{identifier}")]
    public async Task<IActionResult> GetBinding(string identifier, CancellationToken ct)
        => ToActionResult(await LookupAsync(identifier, ct));

    /// <summary>Clears the stale local AZOA binding; requires an audit reason and is logged with the operator's actor id.</summary>
    [HttpPost("{identifier}/unbind")]
    public async Task<IActionResult> Unbind(string identifier, [FromBody] UnbindAzoaAccountRequest? request, CancellationToken ct)
        => ToActionResult(await UnbindAsync(identifier, request, ct));

    private async Task<Result<AzoaBindingResponse>> LookupAsync(string identifier, CancellationToken ct)
    {
        var user = await ResolveUserAsync(identifier, ct);
        if (user is null)
            return Result<AzoaBindingResponse>.NotFound("User not found.");

        return Result<AzoaBindingResponse>.Success(ToResponse(user));
    }

    private async Task<Result<AzoaBindingUnboundResponse>> UnbindAsync(
        string identifier,
        UnbindAzoaAccountRequest? request,
        CancellationToken ct)
    {
        var reason = request?.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > MaximumReasonLength)
            return Result<AzoaBindingUnboundResponse>.ValidationError(
                $"A reason of 1-{MaximumReasonLength} characters is required to unbind an AZOA account.");

        var user = await ResolveUserAsync(identifier, ct);
        if (user is null)
            return Result<AzoaBindingUnboundResponse>.NotFound("User not found.");

        if (string.IsNullOrWhiteSpace(user.azoaAvatarId)
            && string.IsNullOrWhiteSpace(user.azoaWalletId)
            && string.IsNullOrWhiteSpace(user.azoaWalletAddress))
            return Result<AzoaBindingUnboundResponse>.Conflict("This user has no AZOA binding to unbind.");

        var previous = ToResponse(user);
        var operatorActorId = ActorId;

        // One transaction: the user row lock (FOR UPDATE) makes the open-value check and the write atomic against
        // any writer that references the user (an FK insert takes FOR KEY SHARE on it and so waits or is seen).
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            await LockUserAsync(user, ct);

            if (await HasOpenValueAsync(user.id, ct))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return Result<AzoaBindingUnboundResponse>.Conflict(AdminMoneySwitches.UnbindOpenValueRefusal);
            }

            user.azoaAvatarId = null;
            user.azoaWalletId = null;
            user.azoaWalletAddress = null;

            // AZOA's identity binding backing this grade is gone; mirrors the demotion
            // AzoaCustodialAccountService.ProjectVerificationLevel applies for any non-approved status.
            if (user.verificationLevel == VerificationLevel.PRO)
                user.verificationLevel = user.emailVerified.HasValue
                    ? VerificationLevel.VERIFIED
                    : VerificationLevel.ANONYMOUS;
            user.updatedAt = DateTime.UtcNow;

            await _users.UpdateAsync(user, ct);
            await _unitOfWork.SaveChangesAsync(ct);
            await _unitOfWork.CommitTransactionAsync(ct);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }

        _logger.LogWarning(
            "AZOA binding unbound for user {UserId} by operator {OperatorActorId}. Reason: {Reason}. " +
            "Previous avatarId={PreviousAvatarId} walletId={PreviousWalletId} walletAddress={PreviousWalletAddress} verificationLevel={PreviousVerificationLevel}.",
            user.id,
            operatorActorId,
            reason,
            previous.AzoaAvatarId,
            previous.AzoaWalletId,
            previous.AzoaWalletAddress,
            previous.VerificationLevel);

        return Result<AzoaBindingUnboundResponse>.Success(new AzoaBindingUnboundResponse(
            UserId: user.id,
            OperatorActorId: operatorActorId,
            Reason: reason,
            PreviousAzoaAvatarId: previous.AzoaAvatarId,
            PreviousAzoaWalletId: previous.AzoaWalletId,
            PreviousAzoaWalletAddress: previous.AzoaWalletAddress,
            PreviousVerificationLevel: previous.VerificationLevel,
            VerificationLevel: user.verificationLevel.ToString(),
            UnboundAt: user.updatedAt));
    }

    /// <summary>SELECT ... FOR UPDATE on the user row, then reload it so the check reads what is committed. No-op without a context (unit tests).</summary>
    private async Task LockUserAsync(User user, CancellationToken ct)
    {
        if (_context is null)
            return;

        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"User\" WHERE \"id\" = {user.id} FOR UPDATE", ct);
        await _context.Entry(user).ReloadAsync(ct);
    }

    /// <summary>
    /// True while the user is party to anything a stale binding would strand. Each kind and why it is open:
    /// EconomicSettlement AUTHORIZED..AWAITING_RECONCILIATION (value in flight, DRAFT excluded: nothing committed);
    /// TokenAllocation holds not yet Released/Refunded/ReleasedIntoHold; PayoutRequest PENDING/PROCESSING (parked);
    /// FundingIntent DRAFT/SETTLEMENT_PENDING/HOLDING (no terminal outcome yet) or SETTLED with releaseNotBefore in
    /// the future (the node still holds the sponsorship); TaskEscrow FUNDED/DISPUTED (funds locked, RELEASED/REFUNDED
    /// are terminal); PayoutSaleQuote unexpired with no sale or void against it (a live quote can still be taken).
    /// AzoaDeferralLedger "deferrals" are in-memory provider configuration gaps, not per-user value, so not checked.
    /// </summary>
    private async Task<bool> HasOpenValueAsync(string userId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var openSettlementStatuses = new[]
        {
            EconomicSettlementStatus.AUTHORIZED,
            EconomicSettlementStatus.PENDING_DISPATCH,
            EconomicSettlementStatus.SUBMITTED,
            EconomicSettlementStatus.AWAITING_RECONCILIATION,
        };
        if (await _settlements.ExistsAsync(
                s => (s.beneficiaryUserId == userId || s.authorizedByUserId == userId)
                     && openSettlementStatuses.Contains(s.status), ct))
            return true;

        // Terminal hold states mean the node holds nothing for that leg any more.
        if (await _allocations.ExistsAsync(
                a => a.recipientUserId == userId
                     && ((a.holdId != null
                          && a.holdState != AzoaHoldStates.Released
                          && a.holdState != AzoaHoldStates.Refunded
                          && a.holdState != AzoaHoldStates.ReleasedIntoHold)
                         || (a.workerHoldId != null
                             && a.workerHoldState != AzoaHoldStates.Released
                             && a.workerHoldState != AzoaHoldStates.Refunded
                             && a.workerHoldState != AzoaHoldStates.ReleasedIntoHold)), ct))
            return true;

        if (await _payouts.ExistsAsync(
                p => p.userId == userId
                     && (p.status == PayoutStatus.PENDING || p.status == PayoutStatus.PROCESSING), ct))
            return true;

        if (await _fundingIntents.ExistsAsync(
                i => i.funderUserId == userId
                     && (i.status == FundingIntentStatus.DRAFT
                         || i.status == FundingIntentStatus.SETTLEMENT_PENDING
                         || i.status == FundingIntentStatus.HOLDING
                         || (i.status == FundingIntentStatus.SETTLED
                             && i.releaseNotBefore != null && i.releaseNotBefore > now)), ct))
            return true;

        if (await _escrows.ExistsAsync(
                e => e.funderId == userId
                     && (e.status == EscrowStatus.FUNDED || e.status == EscrowStatus.DISPUTED), ct))
            return true;

        var liveQuotes = await _saleQuotes.FindAsync(q => q.userId == userId && q.expiresAt > now, ct);
        foreach (var quote in liveQuotes)
        {
            var taken = await _payouts.ExistsAsync(p => p.quoteId == quote.id, ct);
            var voided = await _saleVoids.ExistsAsync(v => v.quoteId == quote.id, ct);
            if (!taken && !voided)
                return true;
        }

        return false;
    }

    /// <summary>Resolves an operator-supplied identifier as a User id first, then an email.</summary>
    private async Task<User?> ResolveUserAsync(string identifier, CancellationToken ct)
    {
        var trimmed = identifier.Trim();
        var byId = await _users.GetByIdAsync(trimmed, ct);
        if (byId is not null)
            return byId;

        return trimmed.Contains('@', StringComparison.Ordinal)
            ? await _users.FindOneAsync(u => u.email == trimmed, ct)
            : null;
    }

    private static AzoaBindingResponse ToResponse(User user) => new(
        UserId: user.id,
        AzoaAvatarId: user.azoaAvatarId,
        AzoaWalletId: user.azoaWalletId,
        AzoaWalletAddress: user.azoaWalletAddress,
        VerificationLevel: user.verificationLevel.ToString());

    private string ActorId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private IActionResult ToActionResult<T>(Result<T> result)
    {
        if (result.IsSuccess)
            return Ok(result.Value);

        return result.Type switch
        {
            ResultType.NotFound => NotFound(new { error = result.Error }),
            ResultType.ValidationError => BadRequest(new { error = result.Error }),
            ResultType.Unauthorized => Unauthorized(new { error = result.Error }),
            ResultType.Forbidden => Forbid(),
            ResultType.Conflict => Conflict(new { error = result.Error }),
            _ => BadRequest(new { error = result.Error }),
        };
    }
}

/// <summary>Local AZOA binding pointers for one user, safe for operator display.</summary>
public sealed record AzoaBindingResponse(
    string UserId,
    string? AzoaAvatarId,
    string? AzoaWalletId,
    string? AzoaWalletAddress,
    string VerificationLevel);

/// <summary>Reason an operator gives for severing a stale AZOA binding; required for the audit log.</summary>
public sealed record UnbindAzoaAccountRequest(string? Reason);

/// <summary>Confirms an unbind: previous pointers plus who did it and why, for the audit trail.</summary>
public sealed record AzoaBindingUnboundResponse(
    string UserId,
    string OperatorActorId,
    string Reason,
    string? PreviousAzoaAvatarId,
    string? PreviousAzoaWalletId,
    string? PreviousAzoaWalletAddress,
    string PreviousVerificationLevel,
    string VerificationLevel,
    DateTime UnboundAt);
