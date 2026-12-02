namespace ArdaNova.Application.Geo;

using ArdaNova.Domain.Models.Enums;

/// <summary>A place as picked in place search and sent back with a create or update.</summary>
public record PlaceInput
{
    public string Label { get; init; } = string.Empty;
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public string? Locality { get; init; }
    public string? Region { get; init; }
    public string? Country { get; init; }
    public string? CountryCode { get; init; }
    /// <summary>How far from the point the work or guild serves, km (0 to <see cref="PlaceCatalog.MaxServiceRadiusKm"/>).</summary>
    public double? ServiceRadiusKm { get; init; }
    /// <summary>Geocoder that produced it; anything unrecognised is stored as "manual".</summary>
    public string? Source { get; init; }
}

/// <summary>The shared place shape every on-site thing carries.</summary>
public record PlaceDto
{
    public string Id { get; init; } = null!;
    public string Label { get; init; } = null!;
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public string? Locality { get; init; }
    public string? Region { get; init; }
    public string? Country { get; init; }
    public string? CountryCode { get; init; }
    public double? ServiceRadiusKm { get; init; }
    /// <summary>True when the coordinates are a snapped area centre (member home areas), not a point.</summary>
    public bool IsApproximate { get; init; }
}

/// <summary>"Near this point" as typed by a caller: the centre, a radius and what to do with remote work.</summary>
public record GeoQuery(
    double Latitude,
    double Longitude,
    double RadiusKm,
    bool IncludeRemote = true,
    WorkMode? WorkMode = null)
{
    public const double DefaultRadiusKm = 25;

    /// <summary>The query a request's lat/lng/radiusKm parameters describe, or null when no centre was given.</summary>
    public static GeoQuery? From(double? latitude, double? longitude, double? radiusKm, bool includeRemote = true)
        => latitude is null || longitude is null
            ? null
            : new GeoQuery(latitude.Value, longitude.Value, radiusKm ?? DefaultRadiusKm, includeRemote);
}

/// <summary>A member's coarse home area plus how far they will travel.</summary>
public record MemberAreaDto(PlaceDto? Place, int? TravelRadiusKm);

/// <summary>A geocoder hit; nothing here is stored until the user picks one and saves.</summary>
public record GeocodeResult
{
    public string Label { get; init; } = string.Empty;
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public string? Locality { get; init; }
    public string? Region { get; init; }
    public string? Country { get; init; }
    public string? CountryCode { get; init; }
}

/// <summary>Swappable place-search provider; see Geo/AGENTS.md for the provider contract.</summary>
public interface IGeocoder
{
    /// <summary>Provider id stored on the place (for example "nominatim").</summary>
    string Name { get; }

    /// <summary>Attribution the UI must show next to results.</summary>
    string Attribution { get; }

    Task<IReadOnlyList<GeocodeResult>> SearchAsync(string text, int limit, CancellationToken cancellationToken);
}
