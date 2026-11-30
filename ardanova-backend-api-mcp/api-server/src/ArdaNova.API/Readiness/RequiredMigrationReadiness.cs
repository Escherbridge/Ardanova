namespace ArdaNova.API.Readiness;

using System.Data;
using ArdaNova.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>What the database says about the required migration.</summary>
public enum RequiredMigrationState
{
    /// <summary>Finished and not rolled back.</summary>
    Applied,
    /// <summary>The ledger was read and the migration is not applied (or there is no ledger).</summary>
    Absent,
    /// <summary>The database could not be asked; says nothing about the migration.</summary>
    Unreachable,
}

/// <summary>Is the newest migration this build's EF model maps applied? See Readiness/AGENTS.md §Required migration.</summary>
public static class RequiredMigrationReadiness
{
    /// <summary>The newest Prisma migration whose columns this build's EF model selects.</summary>
    public const string RequiredMigration = "20261201000000_production_readiness_money_records";

    /// <summary>Environments that never run the startup gate (test hosts).</summary>
    public static readonly IReadOnlySet<string> SkippedEnvironments =
        new HashSet<string>(["Test", "Testing"], StringComparer.OrdinalIgnoreCase);

    private const string AppliedSql = """
        SELECT EXISTS (
            SELECT 1 FROM _prisma_migrations
            WHERE migration_name = @name AND finished_at IS NOT NULL AND rolled_back_at IS NULL)
        """;

    /// <summary>For /ready: true only when the migration is applied.</summary>
    public static async Task<bool> CheckAsync(ArdaNovaDbContext dbContext, CancellationToken cancellationToken)
        => await ProbeAsync(dbContext, cancellationToken) == RequiredMigrationState.Applied;

    /// <summary>Reads the ledger; a missing ledger table is Absent, any failure to reach the database is Unreachable.</summary>
    public static async Task<RequiredMigrationState> ProbeAsync(ArdaNovaDbContext dbContext, CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        try
        {
            if (openedHere)
                await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = AppliedSql;
            var name = command.CreateParameter();
            name.ParameterName = "name";
            name.Value = RequiredMigration;
            command.Parameters.Add(name);
            return await command.ExecuteScalarAsync(cancellationToken) is true
                ? RequiredMigrationState.Applied
                : RequiredMigrationState.Absent;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return RequiredMigrationState.Absent;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return RequiredMigrationState.Unreachable;
        }
        finally
        {
            if (openedHere && connection.State != ConnectionState.Closed)
                await connection.CloseAsync();
        }
    }

    /// <summary>
    /// Startup gate: true to start. Retries an unreachable database up to <paramref name="attempts"/> times;
    /// refuses (false, critical log naming the migration) when the ledger says it is not applied.
    /// </summary>
    public static async Task<bool> EnsureAppliedAtStartupAsync(
        Func<CancellationToken, Task<RequiredMigrationState>> probe,
        ILogger logger,
        int attempts,
        TimeSpan delay,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            var state = await probe(cancellationToken);
            if (state == RequiredMigrationState.Applied)
                return true;
            if (state == RequiredMigrationState.Absent)
            {
                logger.LogCritical(
                    "Refusing to start: required database migration {Migration} is not applied (finished, not rolled back) in _prisma_migrations. Deploy the client, which runs prisma migrate deploy, first.",
                    RequiredMigration);
                return false;
            }
            logger.LogWarning(
                "Database unreachable while checking required migration {Migration} (attempt {Attempt} of {Attempts}).",
                RequiredMigration, attempt, attempts);
            if (attempt < attempts)
                await Task.Delay(delay, cancellationToken);
        }

        logger.LogCritical(
            "Refusing to start: database unreachable after {Attempts} attempts, so required migration {Migration} could not be confirmed.",
            attempts, RequiredMigration);
        return false;
    }
}
