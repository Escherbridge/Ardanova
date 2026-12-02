namespace ArdaNova.Application.Tests.Flows;

using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Mappings;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Data;
using ArdaNova.Infrastructure.Repositories;
using FluentAssertions;
using MapsterMapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Npgsql.NameTranslation;
using UnitOfWorkOverContext = ArdaNova.Infrastructure.UnitOfWork.UnitOfWork;

/// <summary>
/// An owner deletes their own guild or event: the object's own rows go with it, other people's membership and a funded treasury
/// block it with a plain sentence. Real Postgres with the live schema's RESTRICT foreign keys (EnsureCreated cascades,
/// which would hide the 400 "invalid value" the live API answered). Without <c>ARDANOVA_TEST_POSTGRES</c> every test SKIPS.
/// </summary>
[Trait("Category", "Database")]
public sealed class OwnerDeletionFlowTests : IAsyncLifetime
{
    private const string Oli = "user-oli";
    private const string Max = "user-max";

    private static readonly IMapper Mapper = MappingProfile.CreateMapper();

    private DbContextOptions<ArdaNovaDbContext>? _options;
    private NpgsqlDataSource? _dataSource;

    public async Task InitializeAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(PostgresTestServer.ConnectionString!)
        {
            Database = "ardanova_ownerdelete_" + Guid.NewGuid().ToString("N")[..12],
        };
        var translator = new NpgsqlNullNameTranslator();
        var enumTypes = typeof(ProjectType).Assembly.GetTypes()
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

        await using var context = NewContext();
        await context.Database.EnsureCreatedAsync();
        // Mirrors prisma/migrations/20260718000000_schema_baseline: a guild's own rows are ON DELETE RESTRICT.
        await context.Database.ExecuteSqlRawAsync("""
            DO $$
            DECLARE foreign_key record;
            BEGIN
              FOR foreign_key IN
                SELECT constraint_row.conname AS name, constraint_row.conrelid::regclass AS table_name,
                       pg_get_constraintdef(constraint_row.oid) AS definition
                FROM pg_constraint constraint_row
                WHERE constraint_row.contype = 'f' AND constraint_row.confrelid IN ('"Guild"'::regclass, '"Event"'::regclass)
                  AND constraint_row.conrelid::regclass::text IN
                    ('"GuildMember"', '"GuildInvitation"', '"GuildApplication"', '"GuildReview"', '"GuildUpdate"', '"GuildWallet"', '"GuildFollow"', '"EventAttendee"')
              LOOP
                EXECUTE format('ALTER TABLE %s DROP CONSTRAINT %I', foreign_key.table_name, foreign_key.name);
                EXECUTE format('ALTER TABLE %s ADD CONSTRAINT %I %s', foreign_key.table_name, foreign_key.name,
                  replace(foreign_key.definition, 'ON DELETE CASCADE', 'ON DELETE RESTRICT'));
              END LOOP;
            END $$;
            """);
        var monthAgo = DateTime.UtcNow.AddDays(-30);
        foreach (var id in new[] { Oli, Max })
            context.Users.Add(new User { id = id, email = $"{id}@example.test", name = id, createdAt = monthAgo, updatedAt = monthAgo });
        await context.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (_options is null)
            return;

        await using (var context = NewContext())
            await context.Database.EnsureDeletedAsync();
        if (_dataSource is not null)
            await _dataSource.DisposeAsync();
    }

    [PostgresFact]
    public async Task AnOwner_CanDeleteTheirOwnGuild_WithItsOwnRowsGoingWithIt()
    {
        var guildId = await FoundGuildAsync();
        await using (var context = NewContext())
        {
            var now = DateTime.UtcNow;
            context.GuildFollows.Add(new GuildFollow { id = "follow-1", userId = Max, guildId = guildId, createdAt = now });
            context.GuildUpdates.Add(new GuildUpdate { id = "update-1", guildId = guildId, createdById = Oli, title = "Hello", content = "We exist.", createdAt = now });
            context.GuildWallets.Add(new GuildWallet { id = "wallet-1", guildId = guildId, provider = WalletProvider.PERA, createdAt = now, updatedAt = now });
            await context.SaveChangesAsync();
        }

        var result = await Guilds().DeleteAsync(guildId, new GuildActor(Oli));

        result.IsSuccess.Should().BeTrue(result.Error);
        await using var check = NewContext();
        (await check.Guilds.AnyAsync(guild => guild.id == guildId)).Should().BeFalse();
        (await check.GuildMembers.AnyAsync(member => member.guildId == guildId)).Should().BeFalse("the owner's own membership row goes with the guild");
        (await check.GuildFollows.AnyAsync(follow => follow.guildId == guildId)).Should().BeFalse();
        (await check.GuildUpdates.AnyAsync(update => update.guildId == guildId)).Should().BeFalse();
        (await check.GuildWallets.AnyAsync(wallet => wallet.guildId == guildId)).Should().BeFalse();
        (await check.Users.CountAsync()).Should().Be(2, "people are never deleted with their guild");
    }

    [PostgresFact]
    public async Task AGuildWithAnotherMember_OrAFundedTreasury_RefusesWithAPlainSentence_AndStaysIntact()
    {
        var guildId = await FoundGuildAsync();
        await using (var context = NewContext())
        {
            context.GuildMembers.Add(new GuildMember { id = "member-max", guildId = guildId, userId = Max, role = GuildMemberRole.MEMBER, joinedAt = DateTime.UtcNow });
            await context.SaveChangesAsync();
        }

        var withMember = await Guilds().DeleteAsync(guildId, new GuildActor(Oli));
        withMember.Type.Should().Be(ResultType.BadRequest);
        withMember.Error.Should().Be("This guild still has other members. Remove them before deleting the guild.");

        await using (var context = NewContext())
        {
            context.GuildMembers.Remove(await context.GuildMembers.SingleAsync(member => member.id == "member-max"));
            context.GuildWallets.Add(new GuildWallet { id = "wallet-funded", guildId = guildId, provider = WalletProvider.PERA, balance = 12.5m, createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow });
            await context.SaveChangesAsync();
        }

        var funded = await Guilds().DeleteAsync(guildId, new GuildActor(Oli));
        funded.Type.Should().Be(ResultType.BadRequest);
        funded.Error.Should().Be("This guild's treasury still holds funds. Move them out before deleting the guild.");

        await using var check = NewContext();
        (await check.Guilds.AnyAsync(guild => guild.id == guildId)).Should().BeTrue();
        (await check.GuildMembers.AnyAsync(member => member.guildId == guildId && member.userId == Oli)).Should().BeTrue();
    }

    [PostgresFact]
    public async Task AnEventWithRegistrations_CanBeDeletedByItsOrganiser_TakingItsRegistrationsWithIt()
    {
        var start = DateTime.UtcNow.AddDays(3);
        await using (var context = NewContext())
        {
            context.Events.Add(new Event
            {
                id = "event-open-day", title = "Open day", slug = "open-day", type = EventType.SOCIAL, visibility = EventVisibility.PUBLIC,
                status = EventStatus.SCHEDULED, timezone = "UTC", startDate = start, endDate = start.AddHours(2), organizerId = Oli,
                createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow,
            });
            context.EventAttendees.Add(new EventAttendee { id = "attendee-max", eventId = "event-open-day", userId = Max, status = AttendeeStatus.GOING, rsvpAt = DateTime.UtcNow });
            await context.SaveChangesAsync();
        }

        var context2 = NewContext();
        var events = new EventService(
            new Repository<Event>(context2), new Repository<EventAttendee>(context2), new Repository<User>(context2),
            new UnitOfWorkOverContext(context2), Mapper);
        var result = await events.DeleteAsync("event-open-day");

        result.IsSuccess.Should().BeTrue(result.Error);
        await using var check = NewContext();
        (await check.Events.AnyAsync(row => row.id == "event-open-day")).Should().BeFalse();
        (await check.EventAttendees.AnyAsync(row => row.eventId == "event-open-day")).Should().BeFalse();
        (await check.Users.CountAsync()).Should().Be(2, "the people who registered are untouched");
    }

    private async Task<string> FoundGuildAsync()
    {
        var created = await Guilds().CreateAsync(
            new GuildActor(Oli),
            new CreateGuildDto { Name = "Timber framers", Description = "We frame timber.", Email = "timber@guild.example" });
        created.IsSuccess.Should().BeTrue(created.Error);
        return created.Value!.Id;
    }

    private GuildService Guilds()
    {
        var context = NewContext();
        return new GuildService(
            new Repository<Guild>(context),
            new Repository<GuildMember>(context),
            new Repository<ProjectTask>(context),
            new UnitOfWorkOverContext(context),
            Mapper,
            new Repository<Project>(context),
            new Repository<GuildReview>(context),
            new Repository<GuildInvitation>(context),
            new Repository<GuildApplication>(context),
            new Repository<GuildUpdate>(context),
            new Repository<GuildFollow>(context),
            new Repository<GuildWallet>(context));
    }

    private ArdaNovaDbContext NewContext() => new(_options!);
}
