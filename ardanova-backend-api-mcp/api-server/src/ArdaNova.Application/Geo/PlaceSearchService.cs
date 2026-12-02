namespace ArdaNova.Application.Geo;

using System.Collections.Concurrent;
using ArdaNova.Application.Common.Results;

/// <summary>Place search in front of a geocoder: normalises and bounds the text, caches answers, and never lets callers outrun the provider's rate limit.</summary>
public sealed class PlaceSearchService
{
    public const int MinTextLength = 3;
    public const int MaxTextLength = 120;
    public const int MaxResults = 6;
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromHours(24);
    public static readonly TimeSpan MinimumGap = TimeSpan.FromMilliseconds(1100);
    private const int MaxCachedQueries = 2000;

    private readonly IGeocoder _geocoder;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly ConcurrentDictionary<string, (DateTimeOffset ExpiresAt, IReadOnlyList<GeocodeResult> Results)> _cache = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTimeOffset _lastCall = DateTimeOffset.MinValue;

    public PlaceSearchService(
        IGeocoder geocoder,
        Func<DateTimeOffset>? clock = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _geocoder = geocoder;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _delay = delay ?? Task.Delay;
    }

    public string Attribution => _geocoder.Attribution;

    public string ProviderName => _geocoder.Name;

    public async Task<Result<IReadOnlyList<GeocodeResult>>> SearchAsync(string? text, CancellationToken ct = default)
    {
        var key = string.Join(' ', (text ?? string.Empty).ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (key.Length < MinTextLength)
            return Result<IReadOnlyList<GeocodeResult>>.ValidationError($"Type at least {MinTextLength} characters.");
        if (key.Length > MaxTextLength)
            return Result<IReadOnlyList<GeocodeResult>>.ValidationError($"Place text is limited to {MaxTextLength} characters.");

        if (TryCached(key, out var cached))
            return Result<IReadOnlyList<GeocodeResult>>.Success(cached);

        if (!await _gate.WaitAsync(TimeSpan.FromSeconds(4), ct))
            return Result<IReadOnlyList<GeocodeResult>>.Failure("Place search is busy. Try again in a moment.");
        try
        {
            // Another caller may have answered the same text while this one waited its turn.
            if (TryCached(key, out cached))
                return Result<IReadOnlyList<GeocodeResult>>.Success(cached);

            var wait = _lastCall + MinimumGap - _clock();
            if (wait > TimeSpan.Zero)
                await _delay(wait, ct);
            _lastCall = _clock();

            IReadOnlyList<GeocodeResult> results;
            try
            {
                results = await _geocoder.SearchAsync(key, MaxResults, ct);
            }
            catch (Exception exception) when ((exception is HttpRequestException or TaskCanceledException) && !ct.IsCancellationRequested)
            {
                return Result<IReadOnlyList<GeocodeResult>>.Failure("Place search is unavailable right now.");
            }

            if (_cache.Count >= MaxCachedQueries)
                _cache.Clear();
            _cache[key] = (_clock() + CacheLifetime, results);
            return Result<IReadOnlyList<GeocodeResult>>.Success(results);
        }
        finally
        {
            _gate.Release();
        }
    }

    private bool TryCached(string key, out IReadOnlyList<GeocodeResult> results)
    {
        if (_cache.TryGetValue(key, out var entry) && entry.ExpiresAt > _clock())
        {
            results = entry.Results;
            return true;
        }
        results = Array.Empty<GeocodeResult>();
        return false;
    }
}
