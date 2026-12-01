namespace ArdaNova.API.Controllers;

using ArdaNova.API.Middleware;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.Market;
using ArdaNova.Domain.Models.Enums;
using Microsoft.AspNetCore.Mvc;

/// <summary>The platform-wide token market read; see Application/Market/AGENTS.md.</summary>
/// <remarks>
/// Behind the service key (the global fallback policy) but not ActorAssertion, like the projects list: signed out,
/// the viewer is anonymous; signed in, the signed actor is the viewer. Never a query value.
/// </remarks>
[ApiController]
[Route("api/market")]
public sealed class MarketController : ControllerBase
{
    private readonly IMarketService _market;

    public MarketController(IMarketService market)
    {
        _market = market;
    }

    /// <summary>One page of visible project tokens; pass the previous page's nextCursor to continue.</summary>
    [HttpGet("projects")]
    public async Task<IActionResult> GetProjects(
        [FromQuery] string? sort = null,
        [FromQuery] string? category = null,
        [FromQuery] string? stage = null,
        [FromQuery] string? search = null,
        [FromQuery] string? cursor = null,
        [FromQuery] int? limit = null,
        CancellationToken ct = default)
    {
        var viewerId = ActorAssertionMiddleware.TryGetActorId(User, out var actorId) ? actorId : null;
        var isAdmin = viewerId is not null && User.IsInRole(UserRole.ADMIN.ToString());
        var result = await _market.GetPageAsync(
            new MarketPageRequest(viewerId, isAdmin, sort, category, stage, search, cursor, limit), ct);
        return result.Type switch
        {
            ResultType.Success => Ok(result.Value),
            ResultType.NotFound => NotFound(new { error = result.Error }),
            _ => BadRequest(new { error = result.Error }),
        };
    }
}
