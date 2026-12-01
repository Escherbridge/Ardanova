namespace ArdaNova.Application.Feed;

using ArdaNova.Domain.Models.Enums;

/// <summary>
/// High-water mark per source kind: when the last cycle that read AND applied that kind began. In memory, one
/// per runner (the hosted service), not thread-safe. See Feed/AGENTS.md §Windows for the restart behaviour.
/// </summary>
public sealed class FeedProjectorWatermark
{
    private readonly Dictionary<string, DateTime> _lastReadAt = new();

    /// <summary>
    /// Where a cycle starting at <paramref name="now"/> reads <paramref name="kind"/> from:
    /// min(lastReadAt - margin, now - lookBack), so a stall is caught up instead of skipped.
    /// </summary>
    /// <remarks>The margin is the look-back itself: a row stamped just before the last read began but committed
    /// after it is exactly as late as any row a normal cycle tolerates.</remarks>
    public DateTime SinceFor(FeedSourceType kind, DateTime now, TimeSpan lookBack) => SinceFor(kind.ToString(), now, lookBack);

    /// <summary>The same for a subject-only kind (member, proposal, product).</summary>
    public DateTime SinceFor(FeedSubjectKind kind, DateTime now, TimeSpan lookBack) => SinceFor("subject:" + kind, now, lookBack);

    private DateTime SinceFor(string key, DateTime now, TimeSpan lookBack)
    {
        var steadyState = now - lookBack;
        return _lastReadAt.TryGetValue(key, out var lastReadAt) && lastReadAt - lookBack < steadyState
            ? lastReadAt - lookBack
            : steadyState;
    }

    /// <summary>Records that a read of <paramref name="kind"/> begun at <paramref name="readAt"/> was fully applied.</summary>
    public void Advance(FeedSourceType kind, DateTime readAt) => Advance(kind.ToString(), readAt);

    public void Advance(FeedSubjectKind kind, DateTime readAt) => Advance("subject:" + kind, readAt);

    private void Advance(string key, DateTime readAt)
    {
        if (!_lastReadAt.TryGetValue(key, out var previous) || readAt > previous)
            _lastReadAt[key] = readAt;
    }
}
