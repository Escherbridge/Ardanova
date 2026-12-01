namespace ArdaNova.Application.Feed;

using System.Globalization;
using Microsoft.Extensions.Configuration;

/// <summary>
/// The state-change boost knobs, <c>Feed:*</c> (see Feed/AGENTS.md §Ranking, S4). An invalid or missing value falls back
/// to its default, never to an error: a typo here must not take the feed (or the API) down.
/// </summary>
/// <param name="StateBoostPerTransition">Each significant transition in the window lifts the score by this fraction.</param>
/// <param name="StateBoostWindow">How far back (from the page's asOf) a transition still counts.</param>
/// <param name="StateBoostCap">The most transitions that count.</param>
public sealed record FeedRankingOptions(
    double StateBoostPerTransition = FeedRankingOptions.DefaultBoostPerTransition,
    TimeSpan StateBoostWindow = default,
    int StateBoostCap = FeedRankingOptions.DefaultBoostCap)
{
    public const double DefaultBoostPerTransition = 0.25;
    public const int DefaultBoostCap = 3;
    public static readonly TimeSpan DefaultBoostWindow = TimeSpan.FromDays(7);

    private const double MaxBoostPerTransition = 5;
    private const int MaxBoostCap = 20;
    private static readonly TimeSpan MaxBoostWindow = TimeSpan.FromDays(90);

    public static FeedRankingOptions Default { get; } = new();

    /// <summary>A zero window (the record default) means "not set": the 7-day default.</summary>
    public TimeSpan StateBoostWindow { get; init; } = StateBoostWindow == default ? DefaultBoostWindow : StateBoostWindow;

    /// <summary>Feed:StateBoostPerTransition, Feed:StateBoostWindow (a TimeSpan such as 7.00:00:00), Feed:StateBoostCap.</summary>
    public static FeedRankingOptions FromConfiguration(IConfiguration configuration)
    {
        var perTransition = double.TryParse(configuration["Feed:StateBoostPerTransition"], NumberStyles.Float, CultureInfo.InvariantCulture, out var boost)
            && boost >= 0 && boost <= MaxBoostPerTransition
                ? boost
                : DefaultBoostPerTransition;
        var window = TimeSpan.TryParse(configuration["Feed:StateBoostWindow"], CultureInfo.InvariantCulture, out var span)
            && span > TimeSpan.Zero && span <= MaxBoostWindow
                ? span
                : DefaultBoostWindow;
        var cap = int.TryParse(configuration["Feed:StateBoostCap"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
            && count >= 0 && count <= MaxBoostCap
                ? count
                : DefaultBoostCap;
        return new FeedRankingOptions(perTransition, window, cap);
    }

    /// <summary>1 + perTransition x min(transitions, cap).</summary>
    public double StateBoost(int transitionsInWindow)
        => 1 + StateBoostPerTransition * Math.Min(Math.Max(transitionsInWindow, 0), StateBoostCap);
}
