namespace ArdaNova.API.Tests.Flows;

using System.Text.Json;
using ArdaNova.API.Controllers;
using ArdaNova.API.Filters;
using ArdaNova.Application;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Repositories;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Npgsql.NameTranslation;
using UnitOfWorkOverContext = ArdaNova.Infrastructure.UnitOfWork.UnitOfWork;

/// <summary>
/// An event is one instant (UTC) plus the organiser's zone label. Driven through <see cref="EventsController"/> over the
/// app's own service graph on a throwaway Postgres database: a body as the BFF sends it goes in, and the same instant
/// comes back, whatever zone this process or the server runs in (the dev server runs America/Denver, UTC-7).
/// Without <c>ARDANOVA_TEST_POSTGRES</c> every test reports SKIPPED.
/// </summary>
[Trait("Category", "Database")]
public sealed class EventTimeFlowTests : IAsyncLifetime
{
    private const string Host = "user-host";

    private static readonly JsonSerializerOptions Json = ArdaNovaJson.Configure(new JsonSerializerOptions());

    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _dataSource;
    private ServiceProvider? _services;

    public async Task InitializeAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(PostgresTestServer.ConnectionString!)
        {
            Database = "ardanova_eventtime_" + Guid.NewGuid().ToString("N")[..12],
        };
        var translator = new NpgsqlNullNameTranslator();
        var enumTypes = typeof(EventType).Assembly.GetTypes()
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
            context.Users.Add(new User { id = Host, email = "host@example.test", name = "Hana Host", createdAt = now, updatedAt = now });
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

    // The wire text the BFF sends for 10:00 on 2027-03-10 in Denver (UTC-7, before the 14 March change), in two spellings.
    [PostgresTheory]
    [InlineData("2027-03-10T17:00:00.000Z")]
    [InlineData("2027-03-10T10:00:00-07:00")]
    public async Task An_event_created_for_ten_in_the_morning_Denver_time_is_stored_and_read_back_as_that_instant(string startsAt)
    {
        var created = await CreateAsync(startsAt, "2027-03-10T19:00:00.000Z");

        var read = await ReadAsync(created.Id);

        // The same instant, to the second, as the API writes it to every browser.
        var body = JsonSerializer.Serialize(read, Json);
        using var document = JsonDocument.Parse(body);
        document.RootElement.GetProperty("startDate").GetString().Should().Be("2027-03-10T17:00:00Z");
        document.RootElement.GetProperty("endDate").GetString().Should().Be("2027-03-10T19:00:00Z");
        read.Timezone.Should().Be("America/Denver");
        read.StartDate.Kind.Should().Be(DateTimeKind.Utc);

        // And the column holds the UTC wall time: no zone of the server or the process was applied on the way in.
        await using var context = NewContext();
        var stored = await context.Database
            .SqlQuery<DateTime>($"""SELECT "startDate" AS "Value" FROM "Event" WHERE "id" = {created.Id}""")
            .SingleAsync();
        stored.Should().Be(new DateTime(2027, 3, 10, 17, 0, 0));
    }

    [PostgresFact]
    public async Task A_later_move_of_one_end_keeps_the_other_end_where_it_was()
    {
        var created = await CreateAsync("2027-03-10T17:00:00.000Z", "2027-03-10T19:00:00.000Z");

        await using (var scope = _services!.CreateAsyncScope())
        {
            var controller = ActivatorUtilities.CreateInstance<EventsController>(scope.ServiceProvider);
            var update = JsonSerializer.Deserialize<UpdateEventDto>("""{"endDate":"2027-03-10T20:30:00.000Z"}""", Json)!;
            (await controller.Update(created.Id, update, CancellationToken.None)).Should().BeOfType<OkObjectResult>();
        }

        var read = await ReadAsync(created.Id);
        read.StartDate.Should().Be(new DateTime(2027, 3, 10, 17, 0, 0, DateTimeKind.Utc));
        read.EndDate.Should().Be(new DateTime(2027, 3, 10, 20, 30, 0, DateTimeKind.Utc));
    }

    private async Task<EventDto> CreateAsync(string startsAt, string endsAt)
    {
        var body = $$"""
            {"organizerId":"{{Host}}","title":"Raising day","description":"Bring gloves and a lunch for everyone.",
             "type":"WORKSHOP","isOnline":true,"meetingUrl":"https://meet.example/raising","timezone":"America/Denver",
             "startDate":"{{startsAt}}","endDate":"{{endsAt}}"}
            """;
        var dto = JsonSerializer.Deserialize<CreateEventDto>(body, Json)!;
        await using var scope = _services!.CreateAsyncScope();
        var controller = ActivatorUtilities.CreateInstance<EventsController>(scope.ServiceProvider);
        var created = await controller.Create(dto, CancellationToken.None);
        return created.Should().BeOfType<CreatedAtActionResult>().Subject.Value.Should().BeOfType<EventDto>().Subject;
    }

    /// <summary>One request: a fresh DI scope and its own connection, so nothing is served from a tracked entity.</summary>
    private async Task<EventDto> ReadAsync(string id)
    {
        await using var scope = _services!.CreateAsyncScope();
        var controller = ActivatorUtilities.CreateInstance<EventsController>(scope.ServiceProvider);
        var read = await controller.GetById(id, CancellationToken.None);
        return read.Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<EventDto>().Subject;
    }

    private ArdaNovaDbContext NewContext() => new(_options!);
}
