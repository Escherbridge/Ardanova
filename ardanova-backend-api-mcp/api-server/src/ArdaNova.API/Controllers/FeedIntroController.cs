namespace ArdaNova.API.Controllers;

using ArdaNova.API.Middleware;
using ArdaNova.Application.Feed;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>The "Introduce yourself" prompt for the signed member; see Application/Feed/AGENTS.md §S3 publish.</summary>
[ApiController]
[Route("api/feed/intro")]
[Authorize(Policy = AuthorizationPolicies.ActorAssertion)]
public sealed class FeedIntroController : ControllerBase
{
    private readonly IFeedIntroService _intro;

    public FeedIntroController(IFeedIntroService intro)
    {
        _intro = intro;
    }

    /// <summary>200 <c>{ show }</c>: true only for a member with no written post, no introduction and no dismissal.</summary>
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (!ActorAssertionMiddleware.TryGetActorId(User, out var actorId))
            return Unauthorized(new { error = "A signed-in member is required" });

        return Ok(new FeedIntroResponse(await _intro.ShowAsync(actorId, ct)));
    }

    /// <summary>200 <c>{ show: false }</c>: records the dismissal once; calling again changes nothing.</summary>
    [HttpPost("dismiss")]
    public async Task<IActionResult> Dismiss(CancellationToken ct)
    {
        if (!ActorAssertionMiddleware.TryGetActorId(User, out var actorId))
            return Unauthorized(new { error = "A signed-in member is required" });

        await _intro.DismissAsync(actorId, ct);
        return Ok(new FeedIntroResponse(false));
    }
}

/// <summary>The prompt answer.</summary>
public sealed record FeedIntroResponse(bool Show);
