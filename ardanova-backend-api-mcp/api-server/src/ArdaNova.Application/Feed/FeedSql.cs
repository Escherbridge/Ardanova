namespace ArdaNova.Application.Feed;

using Microsoft.EntityFrameworkCore;

/// <summary>Database functions the feed read composes into SQL; see Feed/AGENTS.md §S4 (keyset).</summary>
public static class FeedSql
{
    /// <summary>COALESCE(lastActivityAt, createdAt), the card's position in the feed. Registered in ArdaNovaDbContext (IsBuiltIn coalesce).</summary>
    [DbFunction("coalesce", IsBuiltIn = true)]
    public static DateTime EffectiveAt(DateTime? lastActivityAt, DateTime createdAt)
        => lastActivityAt ?? createdAt;
}
