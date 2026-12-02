namespace ArdaNova.API.Controllers;

using System.Security.Claims;
using ArdaNova.API.Middleware;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>The skill tree. Reads are open to any API caller; writes name the signed actor. See Services/Implementations/AGENTS.md §Skills.</summary>
[ApiController]
[Route("api/skills")]
public class SkillsController : ControllerBase
{
    private readonly ISkillService _skills;

    public SkillsController(ISkillService skills)
    {
        _skills = skills;
    }

    /// <summary>Search across every tier (q), list a node's children (parent), or with neither the categories.</summary>
    [HttpGet]
    public async Task<IActionResult> Search([FromQuery] string? q, [FromQuery] string? parent, [FromQuery] int limit = 0, CancellationToken ct = default)
        => ToActionResult(await _skills.SearchAsync(q, parent, limit, ct));

    [HttpPost("custom")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> AddCustom([FromBody] AddCustomSkillDto dto, CancellationToken ct)
        => ToActionResult(await _skills.AddCustomAsync(ActorId, dto, ct));

    /// <summary>Members who list at least one of the comma-separated skills, best match first; the caller is left out.</summary>
    [HttpGet("members")]
    [Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
    public async Task<IActionResult> MatchMembers([FromQuery] string? slugs, [FromQuery] int limit = 0, CancellationToken ct = default)
    {
        var requested = (slugs ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return ToActionResult(await _skills.MatchMembersAsync(requested, ActorId, limit, ct));
    }

    [HttpPost("{slug}/merge")]
    [Authorize(Policy = AuthorizationPolicies.ActorAdministrator)]
    public async Task<IActionResult> Merge(string slug, [FromBody] MergeSkillDto dto, CancellationToken ct)
        => ToActionResult(await _skills.MergeAsync(slug, dto, ct));

    [HttpPost("{slug}/promote")]
    [Authorize(Policy = AuthorizationPolicies.ActorAdministrator)]
    public async Task<IActionResult> Promote(string slug, CancellationToken ct)
        => ToActionResult(await _skills.PromoteAsync(slug, ct));

    private string ActorId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    private IActionResult ToActionResult<T>(Result<T> result)
    {
        if (result.IsSuccess)
            return Ok(result.Value);

        return result.Type switch
        {
            ResultType.NotFound => NotFound(new { error = result.Error }),
            ResultType.Unauthorized => Unauthorized(new { error = result.Error }),
            ResultType.Forbidden => Forbid(),
            _ => BadRequest(new { error = result.Error })
        };
    }
}
