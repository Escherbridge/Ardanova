namespace ArdaNova.API.Controllers;

using ArdaNova.Application.Common.Security;
using ArdaNova.Application.Services.Interfaces;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Serves uploaded media from the private bucket by redirecting to a short-lived presigned GET.
/// Callable with the service key alone (the client's /api/media route proxies browsers here); media
/// in public posts and projects must be viewable by anyone who can see the page, so there is no
/// actor check - the key shape and its unguessable suffix are the gate. See Infrastructure/Storage/AGENTS.md.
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
    public async Task<IActionResult> Get(string key, CancellationToken ct)
    {
        if (!MediaKeyPolicy.IsServable(key))
        {
            return BadRequest(new { error = "Invalid media key" });
        }

        var signed = await _storageService.GetPresignedDownloadUrlAsync(key, null, SignedLinkMinutes, ct);
        if (signed.IsFailure)
        {
            return NotFound(new { error = "Media not available" });
        }

        return Redirect(signed.Value!.DownloadUrl);
    }
}
