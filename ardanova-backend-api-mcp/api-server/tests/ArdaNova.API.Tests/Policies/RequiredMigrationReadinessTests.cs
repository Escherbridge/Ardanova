namespace ArdaNova.API.Tests.Policies;

using ArdaNova.API.Readiness;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Infrastructure.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>The required-migration startup gate and /ready check against Prisma's real ledger table on Postgres.</summary>
[Trait("Category", "Database")]
public sealed class RequiredMigrationReadinessTests : IAsyncLifetime
{
    private string? _database;
    private string? _connectionString;
    private readonly RecordingLogger _logger = new();

    public async Task InitializeAsync()
    {
        _database = "ardanova_requiredmig_" + Guid.NewGuid().ToString("N")[..12];
        _connectionString = new NpgsqlConnectionStringBuilder(PostgresTestServer.ConnectionString!) { Database = _database }.ConnectionString;
        await AdminAsync($"CREATE DATABASE \"{_database}\"");
    }

    public async Task DisposeAsync()
    {
        if (_database is null)
            return;
        NpgsqlConnection.ClearAllPools();
        await AdminAsync($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)");
    }

    [PostgresFact]
    public async Task Startup_MigrationAbsent_RefusesToStartAndNamesTheMigration()
    {
        await CreateLedgerAsync();
        await SqlAsync("INSERT INTO _prisma_migrations (id, checksum, finished_at, migration_name) VALUES ('1', 'x', now(), '20261115000000_commercial_primitives_and_receipts')");

        var started = await StartAsync(_connectionString!);

        started.Should().BeFalse();
        _logger.Critical.Should().ContainSingle()
            .Which.Should().Contain(RequiredMigrationReadiness.RequiredMigration).And.Contain("not applied");
    }

    [PostgresFact]
    public async Task Startup_OnlyThePreviousMigrationApplied_RefusesToStartAndNamesTheRequiredMigration()
    {
        await CreateLedgerAsync();
        await SqlAsync("INSERT INTO _prisma_migrations (id, checksum, finished_at, migration_name) VALUES ('1', 'x', now(), '20261205000000_feed_intro_and_activity_text')");

        (await StartAsync(_connectionString!)).Should().BeFalse();
        _logger.Critical.Should().ContainSingle().Which.Should().Contain(RequiredMigrationReadiness.RequiredMigration);
    }

    [PostgresFact]
    public async Task Startup_NoLedgerTable_RefusesToStart()
    {
        (await StartAsync(_connectionString!)).Should().BeFalse("a database Prisma never migrated has no ledger");
        _logger.Critical.Should().ContainSingle().Which.Should().Contain("not applied");
    }

    [PostgresFact]
    public async Task Startup_MigrationApplied_Starts()
    {
        await CreateLedgerAsync();
        await SqlAsync($"INSERT INTO _prisma_migrations (id, checksum, finished_at, migration_name) VALUES ('1', 'x', now(), '{RequiredMigrationReadiness.RequiredMigration}')");

        (await StartAsync(_connectionString!)).Should().BeTrue();
        _logger.Critical.Should().BeEmpty();
    }

    [PostgresFact]
    public async Task Startup_DatabaseBrieflyUnreachable_RetriesThenStarts()
    {
        await CreateLedgerAsync();
        await SqlAsync($"INSERT INTO _prisma_migrations (id, checksum, finished_at, migration_name) VALUES ('1', 'x', now(), '{RequiredMigrationReadiness.RequiredMigration}')");
        // Nothing listens on port 1: the first two probes fail to connect, then the database is "up".
        var unreachable = new NpgsqlConnectionStringBuilder(_connectionString) { Port = 1, Timeout = 2 }.ConnectionString;
        var calls = 0;

        var started = await RequiredMigrationReadiness.EnsureAppliedAtStartupAsync(
            cancellationToken => ProbeAsync(++calls <= 2 ? unreachable : _connectionString!, cancellationToken),
            _logger, attempts: 5, delay: TimeSpan.FromMilliseconds(10), CancellationToken.None);

        started.Should().BeTrue();
        calls.Should().Be(3);
        _logger.Critical.Should().BeEmpty("an unreachable database is retried, never reported as a missing migration");
    }

    [PostgresFact]
    public async Task Startup_DatabaseNeverReachable_RefusesAfterBoundedRetries()
    {
        var unreachable = new NpgsqlConnectionStringBuilder(_connectionString) { Port = 1, Timeout = 2 }.ConnectionString;

        (await StartAsync(unreachable, attempts: 3)).Should().BeFalse();
        _logger.Critical.Should().ContainSingle().Which.Should().Contain("unreachable after 3 attempts");
    }

    [PostgresFact]
    public async Task Ready_OnlyWhenFinishedAndNotRolledBack()
    {
        await CreateLedgerAsync();
        await SqlAsync($"INSERT INTO _prisma_migrations (id, checksum, finished_at, migration_name) VALUES ('2', 'x', NULL, '{RequiredMigrationReadiness.RequiredMigration}')");
        (await ReadyAsync()).Should().BeFalse("a started-but-failed migration is not applied");

        await SqlAsync("UPDATE _prisma_migrations SET finished_at = now(), rolled_back_at = now() WHERE id = '2'");
        (await ReadyAsync()).Should().BeFalse("a rolled-back migration is not applied");

        await SqlAsync($"INSERT INTO _prisma_migrations (id, checksum, finished_at, migration_name) VALUES ('3', 'x', now(), '{RequiredMigrationReadiness.RequiredMigration}')");
        (await ReadyAsync()).Should().BeTrue();
    }

    private Task<bool> StartAsync(string connectionString, int attempts = 2)
        => RequiredMigrationReadiness.EnsureAppliedAtStartupAsync(
            cancellationToken => ProbeAsync(connectionString, cancellationToken),
            _logger, attempts, TimeSpan.FromMilliseconds(10), CancellationToken.None);

    private static async Task<RequiredMigrationState> ProbeAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var context = new ArdaNovaDbContext(new DbContextOptionsBuilder<ArdaNovaDbContext>().UseNpgsql(connectionString)
            .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)).Options);
        return await RequiredMigrationReadiness.ProbeAsync(context, cancellationToken);
    }

    private async Task<bool> ReadyAsync()
    {
        await using var context = new ArdaNovaDbContext(new DbContextOptionsBuilder<ArdaNovaDbContext>().UseNpgsql(_connectionString)
            .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)).Options);
        return await RequiredMigrationReadiness.CheckAsync(context, CancellationToken.None);
    }

    /// <summary>Prisma's own ledger shape (prisma migrate deploy creates it).</summary>
    private Task CreateLedgerAsync() => SqlAsync("""
        CREATE TABLE _prisma_migrations (
            id VARCHAR(36) PRIMARY KEY, checksum VARCHAR(64) NOT NULL, finished_at TIMESTAMPTZ,
            migration_name VARCHAR(255) NOT NULL, logs TEXT, rolled_back_at TIMESTAMPTZ,
            started_at TIMESTAMPTZ NOT NULL DEFAULT now(), applied_steps_count INTEGER NOT NULL DEFAULT 0)
        """);

    private async Task SqlAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task AdminAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(PostgresTestServer.ConnectionString!);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Keeps the formatted text of every Critical entry.</summary>
    private sealed class RecordingLogger : ILogger
    {
        public List<string> Critical { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Critical)
                Critical.Add(formatter(state, exception));
        }
    }
}
