namespace ArdaNova.Infrastructure.Geo;

using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using ArdaNova.Application.Geo;
using Microsoft.Extensions.DependencyInjection;

/// <summary>OpenStreetMap Nominatim place search. Policy and limits: see Geo/AGENTS.md (1 request/second, identifying User-Agent, cached, no autocomplete).</summary>
public sealed class NominatimGeocoder : IGeocoder
{
    public const string DefaultBaseUrl = "https://nominatim.openstreetmap.org/";
    public const string UserAgent = "ardanova-place-search/1.0";

    private readonly HttpClient _http;

    public NominatimGeocoder(HttpClient http) => _http = http;

    public string Name => "nominatim";

    public string Attribution => "Search by OpenStreetMap Nominatim. Data © OpenStreetMap contributors.";

    public async Task<IReadOnlyList<GeocodeResult>> SearchAsync(string text, int limit, CancellationToken cancellationToken)
    {
        // Only the place text the user typed leaves the server; no account, member or request data is attached.
        var url = $"search?format=jsonv2&addressdetails=1&dedupe=1&limit={limit.ToString(CultureInfo.InvariantCulture)}&q={Uri.EscapeDataString(text)}";
        using var response = await _http.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
        return Parse(document.RootElement);
    }

    public static IReadOnlyList<GeocodeResult> Parse(JsonElement root)
    {
        var results = new List<GeocodeResult>();
        if (root.ValueKind != JsonValueKind.Array)
            return results;

        foreach (var item in root.EnumerateArray())
        {
            if (!TryNumber(item, "lat", out var latitude) || !TryNumber(item, "lon", out var longitude))
                continue;
            var label = item.TryGetProperty("display_name", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString() : null;
            if (string.IsNullOrWhiteSpace(label))
                continue;

            var address = item.TryGetProperty("address", out var found) && found.ValueKind == JsonValueKind.Object ? found : default;
            results.Add(new GeocodeResult
            {
                Label = label,
                Latitude = latitude,
                Longitude = longitude,
                Locality = AddressPart(address, "city", "town", "village", "municipality", "hamlet", "suburb"),
                Region = AddressPart(address, "state", "region", "county", "province"),
                Country = AddressPart(address, "country"),
                CountryCode = AddressPart(address, "country_code")?.ToUpperInvariant(),
            });
        }
        return results;
    }

    private static string? AddressPart(JsonElement address, params string[] keys)
    {
        if (address.ValueKind != JsonValueKind.Object)
            return null;
        foreach (var key in keys)
        {
            if (address.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(value.GetString()))
                return value.GetString();
        }
        return null;
    }

    private static bool TryNumber(JsonElement item, string property, out double value)
    {
        value = 0;
        return item.TryGetProperty(property, out var element)
            && element.ValueKind == JsonValueKind.String
            && double.TryParse(element.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}

public static class GeocodingServiceCollectionExtensions
{
    /// <summary>Registers the default provider (Nominatim) and the single cached, throttled search service; swap the provider by registering another <see cref="IGeocoder"/>.</summary>
    public static IServiceCollection AddGeocoding(this IServiceCollection services, string? baseUrl = null)
    {
        services.AddHttpClient<IGeocoder, NominatimGeocoder>(client =>
        {
            client.BaseAddress = new Uri(string.IsNullOrWhiteSpace(baseUrl) ? NominatimGeocoder.DefaultBaseUrl : baseUrl);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(NominatimGeocoder.UserAgent);
            client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
            client.Timeout = TimeSpan.FromSeconds(8);
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

        // One instance per process: the throttle and the cache must be shared by every request.
        services.AddSingleton(provider => new PlaceSearchService(provider.GetRequiredService<IGeocoder>()));
        return services;
    }
}
