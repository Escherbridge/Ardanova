namespace ArdaNova.API.Tests.Policies;

using ArdaNova.API.Readiness;
using ArdaNova.Application.Tests.Support;
using ArdaNova.Infrastructure.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

/// <summary>/ready's required-migration gate against Prisma's real ledger table on Postgres.</summary>
[Trait("Category", "Database")]
public sealed class RequiredMigrationReadinessTests : IAsyncLifetime
{
    private string? _database;
    private string? _connectionString;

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
    public async Task ReadyOnlyWhenTheRequiredMigrationFinishedAndWasNotRolledBack()
    {
        (await CheckAsync()).Should().BeFalse("a database with no Prisma ledger is not ready");

        // Prisma's own ledger shape (prisma migrate deploy creates it).
        await SqlAsync("""
            CREATE TABLE _prisma_migrations (
                id VARCHAR(36) PRIMARY KEY, checksum VARCHAR(64) NOT NULL, finished_at TIMESTAMPTZ,
                migration_name VARCHAR(255) NOT NULL, logs TEXT, rolled_back_at TIMESTAMPTZ,
                started_at TIMESTAMPTZ NOT NULL DEFAULT now(), applied_steps_count INTEGER NOT NULL DEFAULT 0);
            INSERT INTO _prisma_migrations (id, checksum, finished_at, migration_name)
              VALUES ('1', 'x', now(), '20261115000000_commercial_primitives_and_receipts');
            """);
        (await CheckAsync()).Should().BeFalse("only older migrations are applied");

        await SqlAsync($"INSERT INTO _prisma_migrations (id, checksum, finished_at, migration_name) VALUES ('2', 'x', NULL, '{RequiredMigrationReadiness.RequiredMigration}')");
        (await CheckAsync()).Should().BeFalse("a started-but-failed migration is not applied");

        await SqlAsync("UPDATE _prisma_migrations SET finished_at = now(), rolled_back_at = now() WHERE id = '2'");
        (await CheckAsync()).Should().BeFalse("a rolled-back migration is not applied");

        await SqlAsync($"INSERT INTO _prisma_migrations (id, checksum, finished_at, migration_name) VALUES ('3', 'x', now(), '{RequiredMigrationReadiness.RequiredMigration}')");
        (await CheckAsync()).Should().BeTrue();
    }

    private async Task<bool> CheckAsync()
    {
        var options = new DbContextOptionsBuilder<ArdaNovaDbContext>().UseNpgsql(_connectionString).Options;
        await using var context = new ArdaNovaDbContext(options);
        return await RequiredMigrationReadiness.CheckAsync(context, CancellationToken.None);
    }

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
}
