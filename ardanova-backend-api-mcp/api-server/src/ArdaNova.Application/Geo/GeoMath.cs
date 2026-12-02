namespace ArdaNova.Application.Geo;

/// <summary>Great-circle distance, bounding boxes and the member-area snap. See Geo/AGENTS.md.</summary>
public static class GeoMath
{
    public const double EarthRadiusKm = 6371.0088;

    /// <summary>Side of the grid a member's home area is snapped to: 0.04 degrees is about 4.4 km north-south.</summary>
    public const double MemberCellDegrees = 0.04;

    /// <summary>Haversine distance in kilometres (the in-memory twin of the SQL built by <see cref="PlaceFilters"/>).</summary>
    public static double DistanceKm(double latitudeA, double longitudeA, double latitudeB, double longitudeB)
    {
        var deltaLatitude = ToRadians(latitudeB - latitudeA);
        var deltaLongitude = ToRadians(longitudeB - longitudeA);
        var a = Math.Pow(Math.Sin(deltaLatitude / 2), 2)
            + Math.Cos(ToRadians(latitudeA)) * Math.Cos(ToRadians(latitudeB)) * Math.Pow(Math.Sin(deltaLongitude / 2), 2);
        return 2 * EarthRadiusKm * Math.Asin(Math.Sqrt(Math.Min(1, a)));
    }

    /// <summary>Box that contains every point within <paramref name="radiusKm"/>; longitude bounds are null when the box wraps a pole or the antimeridian (the distance test alone then decides).</summary>
    public static (double MinLatitude, double MaxLatitude, double? MinLongitude, double? MaxLongitude) BoundingBox(
        double latitude, double longitude, double radiusKm)
    {
        var latitudeDelta = radiusKm / EarthRadiusKm * 180 / Math.PI;
        var minLatitude = Math.Max(-90, latitude - latitudeDelta);
        var maxLatitude = Math.Min(90, latitude + latitudeDelta);
        if (minLatitude <= -90 || maxLatitude >= 90)
            return (minLatitude, maxLatitude, null, null);

        var longitudeDelta = latitudeDelta / Math.Cos(ToRadians(Math.Max(Math.Abs(minLatitude), Math.Abs(maxLatitude))));
        var minLongitude = longitude - longitudeDelta;
        var maxLongitude = longitude + longitudeDelta;
        return minLongitude < -180 || maxLongitude > 180
            ? (minLatitude, maxLatitude, null, null)
            : (minLatitude, maxLatitude, minLongitude, maxLongitude);
    }

    /// <summary>The centre of the grid cell holding the point: the only coordinates a member's home area ever stores.</summary>
    public static (double Latitude, double Longitude) SnapToMemberCell(double latitude, double longitude)
    {
        double Snap(double value) => Math.Round((Math.Floor(value / MemberCellDegrees) + 0.5) * MemberCellDegrees, 6);
        return (Snap(latitude), Snap(longitude));
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180;
}
