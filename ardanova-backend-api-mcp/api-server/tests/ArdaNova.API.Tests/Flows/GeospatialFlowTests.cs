namespace ArdaNova.API.Tests.Flows;

using ArdaNova.Application;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Geo;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Application.Tasks;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Repositories;
using MapsterMapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Npgsql.NameTranslation;
using UnitOfWorkOverContext = ArdaNova.Infrastructure.UnitOfWork.UnitOfWork;

/// <summary>
/// The geospatial plane end to end on a throwaway Postgres database: the real service graph writes places and the
/// real "near" query (bounding box + haversine, translated to SQL by Npgsql) finds them. Without
/// <c>ARDANOVA_TEST_POSTGRES</c> every test reports SKIPPED. See Application/Geo/AGENTS.md.
/// </summary>
[Trait("Category", "Database")]
public sealed class GeospatialFlowTests : IAsyncLifetime
{
    private const string Member = "member-1";
    private const string ProjectId = "project-1";
    private static readonly ProjectViewer Admin = new("admin-1", true);

    private static readonly PlaceInput Denver = Place("Denver, Colorado, United States", 39.7392, -104.9903, "Denver");
    private static readonly PlaceInput Boulder = Place("Boulder, Colorado, United States", 40.0150, -105.2705, "Boulder");
    private static readonly PlaceInput Tokyo = Place("Tokyo, Japan", 35.6762, 139.6503, "Tokyo");

    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _dataSource;
    private ServiceProvider? _services;

    public async Task InitializeAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(PostgresTestServer.ConnectionString!)
        {
            Database = "ardanova_geo_" + Guid.NewGuid().ToString("N")[..12],
        };
        var translator = new NpgsqlNullNameTranslator();
        var enumTypes = typeof(WorkMode).Assembly.GetTypes()
            .Where(type => type.IsEnum && type.Namespace == "ArdaNova.Domain.Models.Enums")
            .ToList();
        var dataSourceBuilder = new NpgsqlDataSourceBuilder(connection.ConnectionString);
        foreach (var enumType in enumTypes)
            dataSourceBuilder.MapEnum(enumType, enumType.Name, translator);
        _dataSource = dataSourceBuilder.Build();
        _options = new DbContextOptionsBuilder<ArdaNovaDbContext>()
            .UseNpgsql(_dataSource, npgsql =>
            {
                foreach (var enumType in enumTypes)
                    npgsql.MapEnum(enumType, enumType.Name, "public", translator);
            })
            .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .Options;

        await using (var context = NewContext())
        {
            await context.Database.EnsureCreatedAsync();
            var now = DateTime.UtcNow;
            context.Users.Add(new User { id = Member, email = "member@example.test", name = "Mara Member", createdAt = now, updatedAt = now });
            context.Projects.Add(new Project
            {
                id = ProjectId, title = "Neighbourhood solar", slug = "neighbourhood-solar", description = "d", problemStatement = "p",
                solution = "s", categories = "ENERGY", createdById = Member, createdAt = now, updatedAt = now,
            });
            await context.SaveChangesAsync();
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApplication();
        services.AddScoped(_ => NewContext());
        services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
        services.AddScoped<IUnitOfWork, UnitOfWorkOverContext>();
        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public async Task DisposeAsync()
    {
        if (_services is not null)
            await _services.DisposeAsync();
        if (_options is null)
            return;

        await using (var context = NewContext())
            await context.Database.EnsureDeletedAsync();
        if (_dataSource is not null)
            await _dataSource.DisposeAsync();
    }

    [PostgresFact]
    public async Task An_on_site_task_is_found_near_its_place_and_not_outside_the_radius_and_remote_work_follows_include_remote()
    {
        var denverTask = await CreateTaskAsync("Install panels, Denver", Denver);
        var boulderTask = await CreateTaskAsync("Install panels, Boulder", Boulder);
        var tokyoTask = await CreateTaskAsync("Install panels, Tokyo", Tokyo);
        var remoteTask = await CreateTaskAsync("Write the grant", place: null);

        // About 39 km separate Denver and Boulder: a 25 km search around Denver keeps Boulder out, 60 km brings it in.
        (await NearTasksAsync(new GeoQuery(39.74, -104.99, 25, IncludeRemote: false))).Should().BeEquivalentTo([denverTask]);
        (await NearTasksAsync(new GeoQuery(39.74, -104.99, 60, IncludeRemote: false))).Should().BeEquivalentTo([denverTask, boulderTask]);

        // Remote work matches wherever the searcher is, but only when asked for; Tokyo never matches near Denver.
        (await NearTasksAsync(new GeoQuery(39.74, -104.99, 25, IncludeRemote: true))).Should().BeEquivalentTo([denverTask, remoteTask]);
        (await NearTasksAsync(new GeoQuery(39.74, -104.99, 25, IncludeRemote: true, WorkMode.ON_SITE))).Should().BeEquivalentTo([denverTask]);
        (await NearTasksAsync(new GeoQuery(35.68, 139.65, 25, IncludeRemote: false))).Should().BeEquivalentTo([tokyoTask]);
    }

    [PostgresFact]
    public async Task A_huge_radius_is_bounded_by_the_page_and_an_oversized_one_is_refused()
    {
        for (var index = 0; index < 5; index++)
            await CreateTaskAsync($"Site {index}", Denver);

        await using var scope = _services!.CreateAsyncScope();
        var page = await Tasks(scope).SearchAsync(Admin, null, null, null, null, null, 1, 3,
            near: new GeoQuery(39.74, -104.99, PlaceCatalog.MaxSearchRadiusKm, IncludeRemote: false));
        page.Value!.Items.Should().HaveCount(3);
        page.Value.TotalCount.Should().Be(5);

        var refused = await Tasks(scope).SearchAsync(Admin, null, null, null, null, null, 1, 3,
            near: new GeoQuery(39.74, -104.99, PlaceCatalog.MaxSearchRadiusKm + 1));
        refused.IsSuccess.Should().BeFalse();
    }

    [PostgresFact]
    public async Task Replacing_a_places_or_going_remote_leaves_no_orphan_place_row()
    {
        var taskId = await CreateTaskAsync("Moving site", Denver);
        await using (var scope = _services!.CreateAsyncScope())
        {
            var tasks = Tasks(scope);
            (await tasks.UpdateAsync(taskId, new UpdateTaskDto { Place = Boulder })).IsSuccess.Should().BeTrue();
            (await PlaceCountAsync()).Should().Be(1);
            (await tasks.UpdateAsync(taskId, new UpdateTaskDto { WorkMode = WorkMode.REMOTE })).IsSuccess.Should().BeTrue();
        }
        (await PlaceCountAsync()).Should().Be(0);
    }

    [PostgresFact]
    public async Task An_on_site_opportunity_needs_a_place_and_is_found_with_the_same_near_rules()
    {
        await using var scope = _services!.CreateAsyncScope();
        var opportunities = scope.ServiceProvider.GetRequiredService<IOpportunityService>();

        var withoutPlace = await opportunities.CreateAsync(NewOpportunity("Site lead", WorkMode.ON_SITE, null));
        withoutPlace.IsSuccess.Should().BeFalse("on-site work with nowhere to be is not on-site work");

        var onSite = (await opportunities.CreateAsync(NewOpportunity("Site lead", WorkMode.ON_SITE, Denver))).Value!;
        var remote = (await opportunities.CreateAsync(NewOpportunity("Remote analyst", null, null))).Value!;
        onSite.Place!.Label.Should().Be(Denver.Label);
        onSite.IsRemote.Should().BeFalse();
        remote.IsRemote.Should().BeTrue();

        var near = await opportunities.SearchAsync(
            Admin, null, null, null, null, null, null, 1, 50, near: new GeoQuery(39.74, -104.99, 25, IncludeRemote: false));
        near.Value!.Items.Select(item => item.Id).Should().BeEquivalentTo([onSite.Id]);

        var withRemote = await opportunities.SearchAsync(
            Admin, null, null, null, null, null, null, 1, 50, near: new GeoQuery(39.74, -104.99, 25, IncludeRemote: true));
        withRemote.Value!.Items.Select(item => item.Id).Should().BeEquivalentTo([onSite.Id, remote.Id]);
    }

    [PostgresFact]
    public async Task A_members_home_area_is_stored_and_returned_as_a_coarse_cell_never_as_the_point_they_gave()
    {
        await using var scope = _services!.CreateAsyncScope();
        var areas = scope.ServiceProvider.GetRequiredService<MemberAreaService>();
        var exactHome = Place("12 Elm Street, Capitol Hill, Denver, Colorado", 39.733211, -104.973456, "Denver", "Colorado", "United States");

        var saved = await areas.SetAsync(Member, exactHome, travelRadiusKm: 30);
        var read = await areas.GetAsync(Member);

        foreach (var area in new[] { saved.Value!, read.Value! })
        {
            area.TravelRadiusKm.Should().Be(30);
            area.Place!.IsApproximate.Should().BeTrue();
            area.Place.Latitude.Should().NotBe(exactHome.Latitude);
            area.Place.Longitude.Should().NotBe(exactHome.Longitude);
            GeoMath.DistanceKm(exactHome.Latitude, exactHome.Longitude, area.Place.Latitude, area.Place.Longitude)
                .Should().BeLessThan(4, "the snap moves a point at most to the centre of its ~4 km cell");
            area.Place.Label.Should().Be("Denver, Colorado, United States", "a street never survives into a member area");
        }

        // A neighbour a few hundred metres away lands on the very same stored point: the cell cannot be narrowed further.
        var neighbour = await areas.SetAsync(Member, exactHome with { Latitude = exactHome.Latitude + 0.002, Longitude = exactHome.Longitude + 0.002 }, null);
        neighbour.Value!.Place!.Latitude.Should().Be(saved.Value!.Place!.Latitude);
        neighbour.Value.Place.Longitude.Should().Be(saved.Value.Place.Longitude);

        // And the row itself holds no precise coordinate.
        await using var context = NewContext();
        var precise = await context.Database
            .SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM "Place" WHERE "latitude" = {exactHome.Latitude} OR "longitude" = {exactHome.Longitude}""")
            .SingleAsync();
        precise.Should().Be(0);

        (await areas.SetAsync(Member, exactHome, travelRadiusKm: 5000)).IsSuccess.Should().BeFalse();
    }

    private async Task<int> PlaceCountAsync()
    {
        await using var context = NewContext();
        return await context.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM "Place" """).SingleAsync();
    }

    private async Task<string> CreateTaskAsync(string title, PlaceInput? place)
    {
        await using var scope = _services!.CreateAsyncScope();
        var created = await Tasks(scope).CreateAsync(new CreateTaskDto
        {
            ProjectId = ProjectId,
            Title = title,
            WorkMode = place is null ? null : WorkMode.ON_SITE,
            Place = place,
        });
        created.IsSuccess.Should().BeTrue(created.Error);
        return created.Value!.Id;
    }

    private async Task<IReadOnlyList<string>> NearTasksAsync(GeoQuery near)
    {
        await using var scope = _services!.CreateAsyncScope();
        var page = await Tasks(scope).SearchAsync(Admin, null, null, null, null, null, 1, 100, near: near);
        page.IsSuccess.Should().BeTrue(page.Error);
        return page.Value!.Items.Select(item => item.Id).ToList();
    }

    /// <summary>The task service over the real repositories; the claim store and notifications are not part of this flow.</summary>
    private static TaskService Tasks(AsyncServiceScope scope)
    {
        var provider = scope.ServiceProvider;
        return new TaskService(
            provider.GetRequiredService<IRepository<ProjectTask>>(),
            provider.GetRequiredService<IRepository<User>>(),
            provider.GetRequiredService<IRepository<Project>>(),
            provider.GetRequiredService<IRepository<TaskCommerceAgreement>>(),
            provider.GetRequiredService<IUnitOfWork>(),
            provider.GetRequiredService<IMapper>(),
            provider.GetRequiredService<IRepository<Post>>(),
            new Mock<ITaskClaimStore>().Object,
            new Mock<INotificationService>().Object,
            provider.GetRequiredService<PlaceCatalog>());
    }

    private static CreateOpportunityDto NewOpportunity(string title, WorkMode? workMode, PlaceInput? place) => new()
    {
        PosterId = Member,
        Title = title,
        Description = "Hands-on work with the neighbourhood team.",
        Type = OpportunityType.PROJECT_ROLE,
        ExperienceLevel = ExperienceLevel.MID,
        IsOpenForApplications = true,
        WorkMode = workMode,
        Place = place,
    };

    private static PlaceInput Place(string label, double latitude, double longitude, string locality, string? region = null, string? country = null)
        => new() { Label = label, Latitude = latitude, Longitude = longitude, Locality = locality, Region = region, Country = country };

    private ArdaNovaDbContext NewContext() => new(_options!);
}
