namespace ArdaNova.API.Controllers;

using System.Security.Claims;
using ArdaNova.API.Middleware;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.Geo;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>Place search (server-side geocoding) and a member's own coarse home area. See Application/Geo/AGENTS.md.</summary>
[ApiController]
[Route("api/[controller]")]
public class PlacesController : ControllerBase
{
    private readonly PlaceSearchService _search;
    private readonly MemberAreaService _memberAreas;

    public PlacesController(PlaceSearchService search, MemberAreaService memberAreas)
    {
        _search = search;
        _memberAreas = memberAreas;
    }

    /// <summary>Candidate places for the text the caller typed; nothing is stored until the caller saves one on a record.</summary>
    [HttpGet("search")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> Search([FromQuery] string? q, CancellationToken ct)
    {
        var result = await _search.SearchAsync(q, ct);
        if (result.IsSuccess)
            return Ok(new { attribution = _search.Attribution, results = result.Value });

        return result.Type == ResultType.ValidationError
            ? BadRequest(new { error = result.Error })
            : StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = result.Error });
    }

    [HttpGet("me/area")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> GetMyArea(CancellationToken ct)
        => ToActionResult(await _memberAreas.GetAsync(ActorId, ct));

    /// <summary>Sets or clears the caller's home area; always coarsened before it is stored.</summary>
    [HttpPut("me/area")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> SetMyArea([FromBody] SetMemberAreaRequest request, CancellationToken ct)
        => ToActionResult(await _memberAreas.SetAsync(ActorId, request.Place, request.TravelRadiusKm, ct));

    private string ActorId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private IActionResult ToActionResult<T>(Result<T> result)
    {
        if (result.IsSuccess)
            return Ok(result.Value);

        return result.Type switch
        {
            ResultType.NotFound => NotFound(new { error = result.Error }),
            _ => BadRequest(new { error = result.Error }),
        };
    }
}

public record SetMemberAreaRequest(PlaceInput? Place, int? TravelRadiusKm);
