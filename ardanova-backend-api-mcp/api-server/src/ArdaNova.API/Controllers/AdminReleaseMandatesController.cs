namespace ArdaNova.API.Controllers;

using ArdaNova.API.Middleware;
using ArdaNova.Application.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>Administrator view and re-arm of release-mandate windows parked for review. See Services/Implementations/AGENTS.md §Re-arm and acknowledgements.</summary>
[ApiController]
[Route("api/admin/release-mandates")]
[Authorize(Policy = AuthorizationPolicies.AdminApiKey)]
[Authorize(Policy = AuthorizationPolicies.ActorAdministrator)]
public sealed class AdminReleaseMandatesController(IReleaseMandateService mandates) : ControllerBase
{
    /// <summary>Windows in review or past the attempt ceiling, with the code and operator message; also says whether the switch is on.</summary>
    [HttpGet("review")]
    public async Task<IActionResult> Review(CancellationToken ct)
        => Ok(await mandates.ListReviewAsync(ct));

    /// <summary>Re-arms one parked window; the actor is the verified admin, never a body field.</summary>
    [HttpPost("{allocationId}/rearm")]
    public async Task<IActionResult> Rearm(string allocationId, [FromBody] RearmReleaseMandateRequest? request, CancellationToken ct)
    {
        if (!ActorAssertionMiddleware.TryGetActorId(User, out var actorId))
            return Unauthorized();

        var reason = request?.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(request?.HoldId) || string.IsNullOrWhiteSpace(reason))
            return BadRequest(new { error = "The window (holdId) and a reason are required." });
        if (ReleaseMandateRearm.InputError(request.MandateIds, reason) is { } bounds)
            return BadRequest(new { error = bounds });

        var result = await mandates.RearmAsync(allocationId, request.MandateIds, actorId, reason, request.HoldId.Trim(), ct);
        if (result.Rearmed)
            return Ok(new RearmReleaseMandateResponse(allocationId, request.HoldId.Trim(), true, result.MirrorState!, result.AttemptState!, actorId));

        var body = new { error = result.Refusal };
        return result.Refusal switch
        {
            ReleaseMandateRearm.SwitchedOff => StatusCode(StatusCodes.Status403Forbidden, body),
            ReleaseMandateRearm.NotInReview or ReleaseMandateRearm.AcknowledgedElsewhere or ReleaseMandateRearm.WindowMismatch
                or ReleaseMandateRearm.RearmLimitReached => Conflict(body),
            _ => BadRequest(body),
        };
    }
}

/// <summary>The window and the mandate ids the administrator acknowledges, with why. The actor is never read from here.</summary>
public sealed record RearmReleaseMandateRequest(string? HoldId, IReadOnlyList<string>? MandateIds, string? Reason);

/// <summary>What a re-arm did: the window's mirror and attempt state afterwards, and who did it.</summary>
public sealed record RearmReleaseMandateResponse(string AllocationId, string HoldId, bool Rearmed, string State, string AttemptState, string ActedBy);
