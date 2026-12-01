namespace ArdaNova.Infrastructure.Feed;

using ArdaNova.Application.Feed;
using ArdaNova.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

/// <summary>Transaction-scoped advisory lock on a hash of the key (pg_advisory_xact_lock); see Application/Feed/AGENTS.md §S3 publish.</summary>
public sealed class FeedPublishLock(ArdaNovaDbContext context) : IFeedPublishLock
{
    public Task AcquireAsync(string key, CancellationToken ct)
        => context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);

    public Task AcquireSubjectAsync(FeedSubjectRef subject, CancellationToken ct)
        => FeedEnvelopeStore.LockSubjectAsync(context, subject, ct);
}
