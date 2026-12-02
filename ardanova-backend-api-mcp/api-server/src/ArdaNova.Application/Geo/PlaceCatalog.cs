namespace ArdaNova.Application.Geo;

using System.Linq.Expressions;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;

/// <summary>The only writer and reader of <see cref="Place"/> rows; entity services call it, controllers never touch Place directly.</summary>
public sealed class PlaceCatalog
{
    public const double MaxServiceRadiusKm = 100;
    public const double MaxSearchRadiusKm = 500;
    public const int MaxTravelRadiusKm = 500;

    private static readonly HashSet<string> KnownSources = new(StringComparer.OrdinalIgnoreCase) { "nominatim", "manual" };

    private readonly IRepository<Place> _places;

    public PlaceCatalog(IRepository<Place> places) => _places = places;

    /// <summary>Validates the input and adds a new Place row (saved by the caller's unit of work); null input yields no place.</summary>
    public async Task<Result<Place?>> CreateAsync(PlaceInput? input, CancellationToken ct = default)
    {
        if (input is null)
            return Result<Place?>.Success(null);

        var problem = Validate(input);
        if (problem is not null)
            return Result<Place?>.ValidationError(problem);

        var place = new Place
        {
            id = Guid.NewGuid().ToString(),
            label = input.Label.Trim(),
            latitude = input.Latitude,
            longitude = input.Longitude,
            locality = Clean(input.Locality),
            region = Clean(input.Region),
            country = Clean(input.Country),
            countryCode = Clean(input.CountryCode)?.ToUpperInvariant(),
            serviceRadiusKm = input.ServiceRadiusKm,
            isApproximate = false,
            source = input.Source is { } source && KnownSources.Contains(source) ? source.ToLowerInvariant() : "manual",
            createdAt = DateTime.UtcNow,
        };
        await _places.AddAsync(place, ct);
        return Result<Place?>.Success(place);
    }

    /// <summary>
    /// A member's home area. The point is snapped to a ~4 km grid cell centre, the label is cut down to
    /// locality, region and country (never a street), and no service radius is kept, so no precise member position is ever stored.
    /// </summary>
    public async Task<Result<Place?>> CreateMemberAreaAsync(PlaceInput? input, CancellationToken ct = default)
    {
        if (input is null)
            return Result<Place?>.Success(null);

        var problem = Validate(input with { Label = string.IsNullOrWhiteSpace(input.Label) ? "Area" : input.Label, ServiceRadiusKm = null });
        if (problem is not null)
            return Result<Place?>.ValidationError(problem);

        var (latitude, longitude) = GeoMath.SnapToMemberCell(input.Latitude, input.Longitude);
        var locality = Clean(input.Locality);
        var region = Clean(input.Region);
        var country = Clean(input.Country);
        var coarseLabel = string.Join(", ", new[] { locality, region, country }.Where(part => part is not null));
        var place = new Place
        {
            id = Guid.NewGuid().ToString(),
            label = coarseLabel.Length > 0 ? coarseLabel : "Approximate area",
            latitude = latitude,
            longitude = longitude,
            locality = locality,
            region = region,
            country = country,
            countryCode = Clean(input.CountryCode)?.ToUpperInvariant(),
            serviceRadiusKm = null,
            isApproximate = true,
            source = "manual",
            createdAt = DateTime.UtcNow,
        };
        await _places.AddAsync(place, ct);
        return Result<Place?>.Success(place);
    }

    /// <summary>
    /// The one place rule every entity shares: remote work keeps no place; on-site and hybrid work must have one (a new place
    /// replaces the old). Writing a place without naming a mode on remote work makes it on-site.
    /// </summary>
    public async Task<Result<PlaceChoice>> ChooseAsync(
        PlaceInput? input, WorkMode? requestedMode, string? currentPlaceId, WorkMode currentMode, CancellationToken ct = default)
    {
        var mode = requestedMode ?? (input is not null && currentMode == WorkMode.REMOTE ? WorkMode.ON_SITE : currentMode);
        if (mode == WorkMode.REMOTE)
        {
            await DeleteAsync(currentPlaceId, ct);
            return Result<PlaceChoice>.Success(new PlaceChoice(null, mode));
        }

        var created = await CreateAsync(input, ct);
        if (!created.IsSuccess)
            return Result<PlaceChoice>.ValidationError(created.Error!);

        var placeId = created.Value?.id ?? currentPlaceId;
        if (placeId is null)
            return Result<PlaceChoice>.ValidationError("On-site and hybrid work needs a place.");
        if (created.Value is not null)
            await DeleteAsync(currentPlaceId, ct);
        return Result<PlaceChoice>.Success(new PlaceChoice(placeId, mode));
    }

    /// <summary>Removes a place nothing points at any more (each host owns its own row), so replaced places never pile up.</summary>
    private async Task DeleteAsync(string? placeId, CancellationToken ct)
    {
        if (placeId is null)
            return;
        var old = await _places.GetByIdAsync(placeId, ct);
        if (old is not null)
            await _places.DeleteAsync(old, ct);
    }

    public static PlaceDto ToDto(Place place) => new()
    {
        Id = place.id,
        Label = place.label,
        Latitude = place.latitude,
        Longitude = place.longitude,
        Locality = place.locality,
        Region = place.region,
        Country = place.country,
        CountryCode = place.countryCode,
        ServiceRadiusKm = place.serviceRadiusKm,
        IsApproximate = place.isApproximate,
    };

    public async Task<PlaceDto?> GetAsync(string? placeId, CancellationToken ct = default)
        => placeId is null ? null : (await _places.GetByIdAsync(placeId, ct)) is { } place ? ToDto(place) : null;

    /// <summary>One query for many rows; ids with no place are simply absent from the result.</summary>
    public async Task<IReadOnlyDictionary<string, PlaceDto>> GetManyAsync(IEnumerable<string?> placeIds, CancellationToken ct = default)
    {
        var ids = placeIds.Where(id => id is not null).Select(id => id!).Distinct().ToList();
        if (ids.Count == 0)
            return new Dictionary<string, PlaceDto>();
        var rows = await _places.FindAsync(place => ids.Contains(place.id), ct);
        return rows.ToDictionary(place => place.id, ToDto);
    }

    /// <summary>
    /// Turns a caller's "near" query into a filter that stays inside SQL: the matching places are a subquery
    /// (bounding box, then haversine) joined to the entity table, never a list of ids pulled into memory.
    /// </summary>
    public Task<Result<GeoFilter?>> ResolveAsync(GeoQuery? query, CancellationToken ct = default)
    {
        if (query is null)
            return Task.FromResult(Result<GeoFilter?>.Success(null));
        if (double.IsNaN(query.Latitude) || double.IsNaN(query.Longitude) || query.Latitude is < -90 or > 90 || query.Longitude is < -180 or > 180)
            return Task.FromResult(Result<GeoFilter?>.ValidationError("Latitude must be within [-90, 90] and longitude within [-180, 180]."));
        if (double.IsNaN(query.RadiusKm) || query.RadiusKm is <= 0 or > MaxSearchRadiusKm)
            return Task.FromResult(Result<GeoFilter?>.ValidationError($"Radius must be between 0 and {MaxSearchRadiusKm} km."));

        // A pure remote filter has no use for a location.
        var near = query.WorkMode == WorkMode.REMOTE
            ? null
            : _places.Query().Where(PlaceFilters.Within(query.Latitude, query.Longitude, query.RadiusKm));
        return Task.FromResult(Result<GeoFilter?>.Success(new GeoFilter(near, query.IncludeRemote, query.WorkMode)));
    }

    private static string? Validate(PlaceInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Label) || input.Label.Trim().Length > 200)
            return "A place needs a label of 1 to 200 characters.";
        if (double.IsNaN(input.Latitude) || double.IsNaN(input.Longitude)
            || input.Latitude is < -90 or > 90 || input.Longitude is < -180 or > 180)
            return "Latitude must be within [-90, 90] and longitude within [-180, 180].";
        if (input.ServiceRadiusKm is < 0 or > MaxServiceRadiusKm)
            return $"Service radius must be between 0 and {MaxServiceRadiusKm} km.";
        return null;
    }

    private static string? Clean(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed[..Math.Min(trimmed.Length, 120)];
    }
}

/// <summary>The place id and work mode to store after <see cref="PlaceCatalog.ChooseAsync"/>.</summary>
public sealed record PlaceChoice(string? PlaceId, WorkMode Mode);

/// <summary>SQL-translatable place predicates.</summary>
public static class PlaceFilters
{
    /// <summary>Bounding box (uses the latitude/longitude index) then haversine; a place's own service radius widens its reach.</summary>
    public static Expression<Func<Place, bool>> Within(double latitude, double longitude, double radiusKm)
    {
        var box = GeoMath.BoundingBox(latitude, longitude, radiusKm + PlaceCatalog.MaxServiceRadiusKm);
        var latitudeRadians = latitude * Math.PI / 180;
        var longitudeRadians = longitude * Math.PI / 180;
        var cosineLatitude = Math.Cos(latitudeRadians);
        var minLongitude = box.MinLongitude ?? -181;
        var maxLongitude = box.MaxLongitude ?? 181;
        var minLatitude = box.MinLatitude;
        var maxLatitude = box.MaxLatitude;
        var earthRadius = GeoMath.EarthRadiusKm;

        // CASE WHEN in-box THEN haversine ELSE false: SQL evaluates the branch lazily, so asin never sees a point far outside the box.
        return place =>
            place.latitude >= minLatitude && place.latitude <= maxLatitude
            && place.longitude >= minLongitude && place.longitude <= maxLongitude
                ? 2 * earthRadius * Math.Asin(Math.Sqrt(
                    Math.Pow(Math.Sin((place.latitude * Math.PI / 180 - latitudeRadians) / 2), 2)
                    + cosineLatitude * Math.Cos(place.latitude * Math.PI / 180)
                        * Math.Pow(Math.Sin((place.longitude * Math.PI / 180 - longitudeRadians) / 2), 2)))
                    <= radiusKm + (place.serviceRadiusKm ?? 0)
                : false;
    }
}

/// <summary>A resolved "near" query: the places inside it as a subquery, plus the work-mode rules to apply to the entity table.</summary>
public sealed record GeoFilter(IQueryable<Place>? NearPlaces, bool IncludeRemote, WorkMode? WorkMode)
{
    /// <summary>
    /// Entity predicate: the work mode (when asked), and then either a place inside the area or - with remote included - remote work,
    /// which matches wherever the searcher is.
    /// </summary>
    public Expression<Func<T, bool>> Where<T>(Expression<Func<T, string?>> placeId, Expression<Func<T, WorkMode>> workMode)
    {
        var entity = Expression.Parameter(typeof(T), "entity");
        var placeIdBody = new Rebinder(placeId.Parameters[0], entity).Visit(placeId.Body)!;
        var workModeBody = new Rebinder(workMode.Parameters[0], entity).Visit(workMode.Body)!;

        Expression IsRemote() => Expression.Equal(workModeBody, Expression.Constant(Domain.Models.Enums.WorkMode.REMOTE));

        if (WorkMode == Domain.Models.Enums.WorkMode.REMOTE || NearPlaces is null)
            return Expression.Lambda<Func<T, bool>>(IsRemote(), entity);

        // EXISTS (SELECT 1 FROM near_places p WHERE p.id = entity.placeId)
        var place = Expression.Parameter(typeof(Place), "place");
        var sameId = Expression.Lambda<Func<Place, bool>>(
            Expression.Equal(Expression.Property(place, nameof(Place.id)), placeIdBody), place);
        var any = typeof(Queryable).GetMethods()
            .Single(method => method.Name == nameof(Queryable.Any) && method.GetParameters().Length == 2)
            .MakeGenericMethod(typeof(Place));
        Expression inArea = Expression.AndAlso(
            Expression.NotEqual(placeIdBody, Expression.Constant(null, typeof(string))),
            Expression.Call(any, Expression.Property(Expression.Constant(new NearHolder(NearPlaces)), nameof(NearHolder.Places)), Expression.Quote(sameId)));

        var body = IncludeRemote ? Expression.OrElse(IsRemote(), inArea) : inArea;
        if (WorkMode is { } mode)
            body = Expression.AndAlso(Expression.Equal(workModeBody, Expression.Constant(mode)), body);

        return Expression.Lambda<Func<T, bool>>(body, entity);
    }

    // Read through a holder's property, the shape of a captured variable, so EF inlines the subquery and parameterises its closures.
    private sealed record NearHolder(IQueryable<Place> Places);

    private sealed class Rebinder : ExpressionVisitor
    {
        private readonly ParameterExpression _from;
        private readonly ParameterExpression _to;

        public Rebinder(ParameterExpression from, ParameterExpression to)
        {
            _from = from;
            _to = to;
        }

        protected override Expression VisitParameter(ParameterExpression node) => node == _from ? _to : base.VisitParameter(node);
    }
}
