namespace ArdaNova.API.Tests.Services;

using System.Text.Json;
using ArdaNova.Application.Geo;
using ArdaNova.Infrastructure.Geo;

/// <summary>Pure rules of the geospatial plane: distance maths, the member snap, and the place-search provider policy.</summary>
public class GeoPolicyTests
{
    [Theory]
    [InlineData(39.7392, -104.9903, 40.0150, -105.2705, 38.5, 39.5)] // Denver to Boulder
    [InlineData(40.7128, -74.0060, 51.5074, -0.1278, 5530, 5600)]  // New York to London
    [InlineData(0, 179.9, 0, -179.9, 20, 25)]                      // across the antimeridian the short way
    public void Distance_is_the_great_circle_distance_in_kilometres(double latA, double lngA, double latB, double lngB, double min, double max)
        => GeoMath.DistanceKm(latA, lngA, latB, lngB).Should().BeInRange(min, max);

    [Theory]
    [InlineData(39.7392, -104.9903, 25)]
    [InlineData(0.5, 179.9, 50)]      // box would wrap the antimeridian: longitude bounds are dropped, the distance test decides
    [InlineData(89.9, 10, 50)]        // box reaches the pole
    public void The_bounding_box_always_contains_every_point_inside_the_radius(double latitude, double longitude, double radiusKm)
    {
        var box = GeoMath.BoundingBox(latitude, longitude, radiusKm);
        foreach (var bearing in new[] { 0.0, 45, 90, 135, 180, 225, 270, 315 })
        {
            var (pointLatitude, pointLongitude) = Offset(latitude, longitude, radiusKm * 0.99, bearing);
            pointLatitude.Should().BeInRange(box.MinLatitude, box.MaxLatitude);
            if (box.MinLongitude is { } min && box.MaxLongitude is { } max)
                pointLongitude.Should().BeInRange(min, max);
        }
    }

    [Fact]
    public void A_member_cell_is_stable_idempotent_and_about_four_kilometres_wide()
    {
        var (latitude, longitude) = GeoMath.SnapToMemberCell(39.733211, -104.973456);
        GeoMath.SnapToMemberCell(latitude, longitude).Should().Be((latitude, longitude));
        GeoMath.SnapToMemberCell(39.7345, -104.9721).Should().Be((latitude, longitude));
        GeoMath.DistanceKm(latitude, longitude, latitude + GeoMath.MemberCellDegrees, longitude).Should().BeInRange(3.5, 5);
    }

    [Fact]
    public async Task Place_search_asks_the_provider_once_per_text_spaces_calls_a_second_apart_and_refuses_short_text()
    {
        var clock = new FakeClock();
        var provider = new CountingGeocoder();
        var search = new PlaceSearchService(provider, () => clock.Now, (wait, _) => { clock.Now += wait; return Task.CompletedTask; });

        (await search.SearchAsync("de")).IsSuccess.Should().BeFalse("two characters is not a place name");
        provider.Calls.Should().Be(0);

        (await search.SearchAsync("Denver")).Value!.Should().ContainSingle();
        (await search.SearchAsync("  denver ")).Value!.Should().ContainSingle("the same text, however spelled, is answered from the cache");
        provider.Calls.Should().Be(1);

        var before = clock.Now;
        await search.SearchAsync("Boulder");
        provider.Calls.Should().Be(2);
        (clock.Now - before).Should().BeGreaterOrEqualTo(PlaceSearchService.MinimumGap, "the provider allows one request per second");

        clock.Now += PlaceSearchService.CacheLifetime + TimeSpan.FromSeconds(1);
        await search.SearchAsync("Denver");
        provider.Calls.Should().Be(3, "an answer is only kept for a day");
    }

    [Fact]
    public void Nominatim_hits_become_places_with_locality_region_and_country_and_unusable_hits_are_dropped()
    {
        using var document = JsonDocument.Parse("""
            [
              {"lat":"39.7392364","lon":"-104.984862","display_name":"Denver, Colorado, United States",
               "address":{"city":"Denver","state":"Colorado","country":"United States","country_code":"us"}},
              {"lat":"x","lon":"1","display_name":"Broken"},
              {"lat":"40.0","lon":"-105.0","display_name":"Gold Hill","address":{"hamlet":"Gold Hill","county":"Boulder County"}}
            ]
            """);

        var results = NominatimGeocoder.Parse(document.RootElement);

        results.Should().HaveCount(2);
        results[0].Should().Be(new GeocodeResult
        {
            Label = "Denver, Colorado, United States", Latitude = 39.7392364, Longitude = -104.984862,
            Locality = "Denver", Region = "Colorado", Country = "United States", CountryCode = "US",
        });
        results[1].Locality.Should().Be("Gold Hill");
        results[1].Region.Should().Be("Boulder County");
    }

    private static (double Latitude, double Longitude) Offset(double latitude, double longitude, double distanceKm, double bearingDegrees)
    {
        var angular = distanceKm / GeoMath.EarthRadiusKm;
        var bearing = bearingDegrees * Math.PI / 180;
        var lat1 = latitude * Math.PI / 180;
        var lng1 = longitude * Math.PI / 180;
        var lat2 = Math.Asin(Math.Sin(lat1) * Math.Cos(angular) + Math.Cos(lat1) * Math.Sin(angular) * Math.Cos(bearing));
        var lng2 = lng1 + Math.Atan2(Math.Sin(bearing) * Math.Sin(angular) * Math.Cos(lat1), Math.Cos(angular) - Math.Sin(lat1) * Math.Sin(lat2));
        return (lat2 * 180 / Math.PI, lng2 * 180 / Math.PI);
    }

    private sealed class FakeClock
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    }

    private sealed class CountingGeocoder : IGeocoder
    {
        public int Calls { get; private set; }
        public string Name => "fake";
        public string Attribution => "fake";

        public Task<IReadOnlyList<GeocodeResult>> SearchAsync(string text, int limit, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<GeocodeResult>>([new GeocodeResult { Label = text, Latitude = 1, Longitude = 2 }]);
        }
    }
}
