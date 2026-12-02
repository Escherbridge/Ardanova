namespace ArdaNova.Infrastructure.Storage;

using ArdaNova.Application.Services.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>Best-effort startup step: applies the bucket CORS rule browsers need for direct presigned PUTs.</summary>
public sealed class S3CorsInitializer : BackgroundService
{
    private readonly IStorageService _storage;
    private readonly StorageConfiguration _config;
    private readonly ILogger<S3CorsInitializer> _logger;

    public S3CorsInitializer(
        IStorageService storage,
        IOptions<StorageConfiguration> config,
        ILogger<S3CorsInitializer> logger)
    {
        _storage = storage;
        _config = config.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var origins = _config.S3.CorsAllowedOrigins;
        if (origins.Count == 0 || _storage is not S3StorageService s3)
        {
            return;
        }

        try
        {
            await s3.EnsureCorsAsync(origins, stoppingToken);
            _logger.LogInformation("Bucket CORS ensured for {OriginCount} origin(s)", origins.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never block boot: uploads fail in the browser until CORS is fixed, everything else works.
            _logger.LogWarning(ex, "Could not apply bucket CORS; browser direct uploads may be blocked");
        }
    }
}
