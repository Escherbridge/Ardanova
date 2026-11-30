namespace ArdaNova.Infrastructure.Repositories;

using ArdaNova.Application.Services.Implementations;
using ArdaNova.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

/// <summary>Per-member advisory lock held to the end of the open transaction; same family as the sale admission lock.</summary>
public sealed class CashOutIntentLock(ArdaNovaDbContext context) : ICashOutIntentLock
{
    public Task AcquireAsync(string userId, CancellationToken ct)
        => context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"cash-out:" + userId}, 0))", ct);
}
