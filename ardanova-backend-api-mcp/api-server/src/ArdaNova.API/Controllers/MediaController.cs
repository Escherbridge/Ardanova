namespace ArdaNova.API.Controllers;

using ArdaNova.Application.Common.Security;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.API.Middleware;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

/// <summary>
/// Serves uploaded media from the private bucket by redirecting to a short-lived presigned GET.
/// Callable with the service key alone (the client's /api/media route proxies browsers here). Only keys
/// under a public folder (<see cref="MediaKeyPolicy.PublicFolders"/>) are signed; every other upload stays
/// private and is reachable only through the actor-checked AttachmentsController. See Infrastructure/Storage/AGENTS.md.
/// </summary>
[ApiController]
[Route("api/media")]
public class MediaController : ControllerBase
{
    /// <summary>How long the signed link a browser is redirected to stays valid.</summary>
    public const int SignedLinkMinutes = 15;

    private readonly IStorageService _storageService;

    public MediaController(IStorageService storageService)
    {
        _storageService = storageService;
    }

    [HttpGet("{**key}")]
    [EnableRateLimiting(ActorRateLimiting.MediaReadPolicy)]
    public async Task<IActionResult> Get(string key, CancellationToken ct)
    {
        if (!MediaKeyPolicy.IsWellFormed(key))
        {
            return BadRequest(new { error = "Invalid media key" });
        }

        if (!MediaKeyPolicy.IsPublic(key))
        {
            // Private keys read as missing, never as forbidden, so their existence is not confirmed.
            return NotFound(new { error = "Media not available" });
        }

        var signed = await _storageService.GetPresignedDownloadUrlAsync(key, null, SignedLinkMinutes, ct);
        if (signed.IsFailure)
        {
            return NotFound(new { error = "Media not available" });
        }

        return Redirect(signed.Value!.DownloadUrl);
    }
}
