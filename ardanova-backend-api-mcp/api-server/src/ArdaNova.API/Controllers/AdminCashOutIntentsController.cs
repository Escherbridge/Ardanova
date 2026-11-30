namespace ArdaNova.API.Controllers;

using ArdaNova.API.Middleware;
using ArdaNova.Application.Services.Implementations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>Administrator read of cash-out intents parked for review. See Services/Implementations/AGENTS.md §Cash-out intent.</summary>
[ApiController]
[Route("api/admin/cash-out-intents")]
[Authorize(Policy = AuthorizationPolicies.AdminApiKey)]
[Authorize(Policy = AuthorizationPolicies.ActorAdministrator)]
public sealed class AdminCashOutIntentsController(CashOutIntentStore intents) : ControllerBase
{
    /// <summary>Intents unresolved past the window; the operator resolves each through the member's void-or-reveal route.</summary>
    [HttpGet("review")]
    public async Task<IActionResult> Review(CancellationToken ct)
        => Ok((await intents.ListNeedingReviewAsync(ct)).Select(row => new CashOutIntentReviewRow(
            row.id, row.userId, row.requestKey, row.amountMinorUnits, row.currencyCode, row.state.ToString(), row.nodeStatus,
            row.createdAt, row.lastCheckedAt)));
}

/// <summary>One cash-out intent an operator has to resolve.</summary>
public sealed record CashOutIntentReviewRow(
    string IntentId, string UserId, string RequestKey, long AmountMinorUnits, string CurrencyCode, string State, string? NodeStatus,
    DateTime CreatedAt, DateTime? LastCheckedAt);
