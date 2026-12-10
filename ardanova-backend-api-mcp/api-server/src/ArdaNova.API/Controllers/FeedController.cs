namespace ArdaNova.API.Controllers;

using ArdaNova.API.Middleware;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.Feed;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

/// <summary>The one polymorphic feed: infinite ranked scroll, home or scoped; see Application/Feed/AGENTS.md §Paging.</summary>
/// <remarks>
/// Behind the service key (the global fallback policy) but not ActorAssertion: signed out, the viewer is anonymous
/// and gets the PUBLIC subset; signed in, the signed actor is the viewer. Never a query value.
/// </remarks>
[ApiController]
[Route("api/feed")]
public sealed class FeedController : ControllerBase
{
    private readonly IFeedService _feed;

    public FeedController(IFeedService feed)
    {
        _feed = feed;
    }

    /// <summary>
    /// One page; pass the previous page's nextCursor to continue. scope: home | project:{id} | guild:{id} | tag:{tag}.
    /// view: all | needs-you | following | mine; kinds: comma-separated subject kinds (unknown ones are ignored).
    /// Changing scope, view or kinds needs a new cursor (the old one is refused with 400).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Get(
        [FromQuery] string? cursor = null,
        [FromQuery] int? limit = null,
        [FromQuery] string? scope = null,
        [FromQuery] string? view = null,
        [FromQuery] string? kinds = null,
        CancellationToken ct = default)
    {
        var result = await _feed.GetPageAsync(new FeedPageRequest(ViewerId, scope, cursor, limit, view, kinds), ct);
        return result.Type switch
        {
            ResultType.Success => Ok(result.Value),
            ResultType.NotFound => NotFound(new { error = result.Error }),
            _ => BadRequest(new { error = result.Error }),
        };
    }

    /// <summary>
    /// How many cards the viewer may read have moved since <c>asOf</c> (capped at 99, with <c>capped</c> set beyond it).
    /// Same read gate and the same global per-actor rate limit as the feed read; scope, view and kinds mirror the feed on screen.
    /// </summary>
    [HttpGet("new-since")]
    public async Task<IActionResult> NewSince(
        [FromQuery] DateTimeOffset? asOf = null,
        [FromQuery] string? scope = null,
        [FromQuery] string? view = null,
        [FromQuery] string? kinds = null,
        CancellationToken ct = default)
    {
        if (asOf is not { } since)
            return BadRequest(new { error = "asOf is required: the ISO 8601 time the feed page was pinned to" });

        var result = await _feed.CountNewSinceAsync(new FeedNewSinceRequest(ViewerId, since.UtcDateTime, scope, view, kinds), ct);
        return result.Type switch
        {
            ResultType.Success => Ok(result.Value),
            ResultType.NotFound => NotFound(new { error = result.Error }),
            _ => BadRequest(new { error = result.Error }),
        };
    }

    /// <summary>
    /// The feed post behind each listed object (kind: PROJECT | GUILD | EVENT | OPPORTUNITY | PROPOSAL, ids: comma-separated, at most 50)
    /// with its counters, the viewer's follow, and activity; an object with no readable post is simply absent. Same read gate as the feed.
    /// </summary>
    [HttpGet("social")]
    [EnableRateLimiting(ActorRateLimiting.FeedSocialReadPolicy)]
    public async Task<IActionResult> Social(
        [FromQuery] string? kind = null,
        [FromQuery] string? ids = null,
        CancellationToken ct = default)
    {
        var subjectIds = (ids ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var result = await _feed.GetSocialAsync(new FeedSocialRequest(ViewerId, kind, subjectIds), ct);
        return result.Type switch
        {
            ResultType.Success => Ok(result.Value),
            _ => BadRequest(new { error = result.Error }),
        };
    }

    private string? ViewerId => ActorAssertionMiddleware.TryGetActorId(User, out var actorId) ? actorId : null;
}
