namespace ArdaNova.API.Readiness;

using System.Data;
using ArdaNova.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

/// <summary>Is the newest migration this build's EF model maps applied? See Readiness/AGENTS.md §Required migration.</summary>
public static class RequiredMigrationReadiness
{
    /// <summary>The newest Prisma migration whose columns this build's EF model selects.</summary>
    public const string RequiredMigration = "20261201000000_production_readiness_money_records";

    private const string AppliedSql = """
        SELECT EXISTS (
            SELECT 1 FROM _prisma_migrations
            WHERE migration_name = @name AND finished_at IS NOT NULL AND rolled_back_at IS NULL)
        """;

    /// <summary>True only when the ledger shows the migration finished and not rolled back; false when absent or unreadable.</summary>
    public static async Task<bool> CheckAsync(ArdaNovaDbContext dbContext, CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        if (openedHere)
            await connection.OpenAsync(cancellationToken);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = AppliedSql;
            var name = command.CreateParameter();
            name.ParameterName = "name";
            name.Value = RequiredMigration;
            command.Parameters.Add(name);
            return await command.ExecuteScalarAsync(cancellationToken) is true;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        finally
        {
            if (openedHere)
                await connection.CloseAsync();
        }
    }
}
