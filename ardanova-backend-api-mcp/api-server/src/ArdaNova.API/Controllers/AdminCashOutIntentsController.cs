namespace ArdaNova.API.Controllers;

using ArdaNova.API.Middleware;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Infrastructure.Azoa;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>Administrator read and resolution of cash-out intents held for review. See Services/Implementations/AGENTS.md §Cash-out intent.</summary>
[ApiController]
[Route("api/admin/cash-out-intents")]
[Authorize(Policy = AuthorizationPolicies.AdminApiKey)]
[Authorize(Policy = AuthorizationPolicies.ActorAdministrator)]
public sealed class AdminCashOutIntentsController(
    CashOutIntentStore intents,
    ICashOutService cashOut,
    MoneySwitches switches,
    ILogger<AdminCashOutIntentsController> logger) : ControllerBase
{
    private const int MaximumReasonLength = 1000;
    private static readonly System.Text.RegularExpressions.Regex IntentIdShape = new(@"\A[A-Za-z0-9_-]{1,64}\z", System.Text.RegularExpressions.RegexOptions.Compiled);
    public const string ConsentWithdrawnMessage = "This cannot be resolved while the member's consent is withdrawn.";
    public const string NodeRefusedMessage =
        "The node refused this resolution for this member (consent, verification or access); check the member's account before retrying.";

    /// <summary>Intents held for review, oldest first, at most <see cref="CashOutIntentStore.ReviewReadLimit"/>.</summary>
    [HttpGet("review")]
    public async Task<IActionResult> Review(CancellationToken ct)
    {
        var page = await intents.ListNeedingReviewAsync(ct);
        Response.Headers["X-Review-Truncated"] = page.Truncated ? "true" : "false";
        return Ok(page.Rows.Select(row => new CashOutIntentReviewRow(
            row.id, row.userId, row.requestKey, row.amountMinorUnits, row.currencyCode, row.state.ToString(), row.nodeStatus,
            row.createdAt, row.lastCheckedAt, row.attemptCount)));
    }

    /// <summary>
    /// Void-or-reveal on behalf of the intent's member; only the node's answer changes the intent. The actor is the verified
    /// admin, never a body field; there is no audit table, so who/what/why goes to the structured log with the correlation id.
    /// </summary>
    [HttpPost("{intentId}/resolve")]
    public async Task<IActionResult> Resolve(string intentId, [FromBody] ResolveCashOutIntentRequest? request, CancellationToken ct)
    {
        if (!ActorAssertionMiddleware.TryGetActorId(User, out var actorId))
            return Unauthorized();

        // Ids are short tokens; anything else is refused before it can reach a log line.
        if (!IntentIdShape.IsMatch(intentId))
        {
            LogResolution("(malformed)", null, actorId, "refused-malformed-id", "-", CorrelationIdMiddleware.Current(HttpContext));
            return NotFound(new { error = "No such cash-out intent." });
        }

        var reason = request?.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > MaximumReasonLength)
            return BadRequest(new { error = $"A reason of 1-{MaximumReasonLength} characters is required." });

        var correlationId = CorrelationIdMiddleware.Current(HttpContext);
        if (!switches.CashOut)
        {
            LogResolution(intentId, null, actorId, "refused-switch-off", reason, correlationId);
            return StatusCode(StatusCodes.Status403Forbidden, MoneyRefusal.ToErrorBody(MoneyRefusal.For(
                MoneyRefusalCodes.PaymentsNotConfigured, "Cash-out is not switched on, so nothing can be resolved with the node.")));
        }

        var intent = await intents.ReadByIdAsync(intentId, ct);
        if (intent is null)
        {
            LogResolution(intentId, null, actorId, "refused-not-found", reason, correlationId);
            return NotFound(new { error = "No such cash-out intent." });
        }

        if (!CashOutIntentStore.IsUnresolved(intent))
        {
            LogResolution(intentId, intent.userId, actorId, "refused-already-settled", reason, correlationId);
            return Conflict(new { error = "This cash-out intent is already settled.", state = intent.state.ToString() });
        }

        var result = await cashOut.VoidWithdrawalAsync(intent.userId, intent.requestKey, ct);
        if (result.IsSuccess && result.Value is { Outcome: "voided", CashOut: null })
        {
            LogResolution(intent.id, intent.userId, actorId, "voided", reason, correlationId);
            return Ok(new { outcome = "voided", intentId });
        }

        if (result.IsSuccess && result.Value is { Outcome: "revealed", CashOut: { } revealed })
        {
            LogResolution(intent.id, intent.userId, actorId, "revealed", reason, correlationId);
            return Ok(new { outcome = "revealed", intentId, cashOut = revealed });
        }

        LogResolution(intent.id, intent.userId, actorId, "unresolved", reason, correlationId);
        var refusalCode = result.Code?.Trim().ToUpperInvariant();
        if (refusalCode == UpstreamFailureCodes.ConsentRequired)
            return Conflict(new { error = ConsentWithdrawnMessage, code = "consent_withdrawn" });
        if (refusalCode == "FORBIDDEN")
            return Conflict(new { error = NodeRefusedMessage, code = "node_refused" });
        return Conflict(MoneyRefusal.ToErrorBody(MoneyRefusal.ForFailedVoid(
            result, MoneyRefusalContext.CashOutGeneral, "The node did not answer; the intent is unchanged.")));
    }

    // One audit line for every resolve attempt that reaches the intent check, accepted or refused; userId is null when no intent was found.
    private void LogResolution(string intentId, string? userId, string actorId, string outcome, string reason, string correlationId)
        => logger.LogWarning(
            "Cash-out intent {IntentId} of user {UserId} resolved by admin {AdminActorId}: outcome {Outcome}, reason {Reason}, correlation {CorrelationId}",
            intentId, userId, actorId, outcome, reason, correlationId);
}

/// <summary>Why the operator is resolving the intent. The actor is never read from here.</summary>
public sealed record ResolveCashOutIntentRequest(string? Reason);

/// <summary>One cash-out intent an operator has to resolve.</summary>
public sealed record CashOutIntentReviewRow(
    string IntentId, string UserId, string RequestKey, long AmountMinorUnits, string CurrencyCode, string State, string? NodeStatus,
    DateTime CreatedAt, DateTime? LastCheckedAt, int AttemptCount);
