namespace ArdaNova.API.Controllers;

using System.Globalization;
using ArdaNova.API.Middleware;
using ArdaNova.Application.Feed;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

/// <summary>Publishing to the feed: one mutation for a note, an object's card or a member's introduction; see Application/Feed/AGENTS.md §S3 publish.</summary>
/// <remarks>The author is always the signed actor, never a request value.</remarks>
[ApiController]
[Route("api/feed/items")]
[Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
public sealed class FeedItemsController : ControllerBase
{
    private readonly IFeedPublishService _publish;

    public FeedItemsController(IFeedPublishService publish)
    {
        _publish = publish;
    }

    /// <summary>200 with the card and whether it was created, restored, updated or unchanged; 400/403/404/422/429 otherwise.</summary>
    [HttpPost]
    public async Task<IActionResult> Publish([FromBody] FeedPublishRequest request, CancellationToken ct)
    {
        if (!ActorAssertionMiddleware.TryGetActorId(User, out var actorId))
            return Unauthorized(new { error = "A signed-in author is required" });

        var result = await _publish.PublishAsync(actorId, request, ct);
        if (result.IsSuccess)
            return Ok(result.Value);

        var body = new { error = result.Error };
        switch (result.Status)
        {
            case FeedPublishStatus.RateLimited:
                Response.Headers.RetryAfter = (result.RetryAfterSeconds ?? 60).ToString(CultureInfo.InvariantCulture);
                return StatusCode(StatusCodes.Status429TooManyRequests, body);
            case FeedPublishStatus.Forbidden:
                return StatusCode(StatusCodes.Status403Forbidden, body);
            case FeedPublishStatus.NotFound:
                return NotFound(body);
            case FeedPublishStatus.NotEligible:
                return UnprocessableEntity(body);
            case FeedPublishStatus.Unauthorized:
                return Unauthorized(body);
            default:
                return BadRequest(body);
        }
    }
}
