namespace ArdaNova.Application.Settings;

using System.Linq.Expressions;
using Microsoft.Extensions.Configuration;

/// <summary>
/// <c>Directory:HiddenAccountIdPrefixes</c>: accounts whose id starts with a listed prefix (QA fixtures in a demo) are left out of
/// the member directory, get no "joined" card and have their cards hidden from everyone but themselves. It only ever hides.
/// Empty by default, so nothing changes unless configured. See Settings/AGENTS.md §Directory.
/// </summary>
public sealed class DirectoryOptions
{
    public const string HiddenPrefixesKey = "Directory:HiddenAccountIdPrefixes";

    /// <summary>The shortest prefix accepted: an empty or one-letter prefix would hide most of the platform by accident.</summary>
    public const int MinimumPrefixLength = 3;

    private static readonly System.Reflection.MethodInfo StartsWith =
        typeof(string).GetMethod(nameof(string.StartsWith), [typeof(string)])!;

    public static DirectoryOptions None { get; } = new([], []);

    private DirectoryOptions(IReadOnlyList<string> hiddenPrefixes, IReadOnlyList<string> rejected)
    {
        HiddenAccountIdPrefixes = hiddenPrefixes;
        Rejected = rejected;
    }

    /// <summary>The valid prefixes, ordinal and case-sensitive.</summary>
    public IReadOnlyList<string> HiddenAccountIdPrefixes { get; }

    /// <summary>Configured entries that were too short and therefore ignored (for one startup warning).</summary>
    public IReadOnlyList<string> Rejected { get; }

    public bool AnyHidden => HiddenAccountIdPrefixes.Count > 0;

    /// <summary>A list (<c>:0</c>, <c>:1</c>...) or one comma-separated value; entries under three characters are rejected, never applied.</summary>
    public static DirectoryOptions FromConfiguration(IConfiguration? configuration)
    {
        var section = configuration?.GetSection(HiddenPrefixesKey);
        if (section is null)
            return None;

        var entries = section.GetChildren().Select(child => child.Value).Append(section.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .SelectMany(value => value!.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToList();
        var accepted = entries.Where(entry => entry.Length >= MinimumPrefixLength).Distinct(StringComparer.Ordinal).ToList();
        var rejected = entries.Where(entry => entry.Length < MinimumPrefixLength).ToList();
        return accepted.Count == 0 && rejected.Count == 0 ? None : new DirectoryOptions(accepted, rejected);
    }

    /// <summary>Whether this account id belongs to a hidden account.</summary>
    public bool Hides(string? accountId)
        => accountId is not null && HiddenAccountIdPrefixes.Any(prefix => accountId.StartsWith(prefix, StringComparison.Ordinal));

    /// <summary>
    /// A predicate over the rows' account id that is true for every row NOT hidden, or for the viewer's own rows; null when
    /// nothing is hidden (apply no filter at all). Built from constant prefixes so EF translates it to LIKE.
    /// </summary>
    public Expression<Func<TRow, bool>>? VisibleTo<TRow>(Expression<Func<TRow, string>> accountIdOf, string? viewerAccountId = null)
    {
        if (!AnyHidden)
            return null;

        var hidden = HiddenAccountIdPrefixes
            .Select(prefix => (Expression)Expression.Call(accountIdOf.Body, StartsWith, Expression.Constant(prefix)))
            .Aggregate(Expression.OrElse);
        Expression visible = Expression.Not(hidden);
        if (viewerAccountId is not null)
        {
            // A closure member, so EF sends the viewer as a parameter and keeps one cached query shape for every viewer.
            var viewer = Expression.Property(Expression.Constant(new ViewerBox(viewerAccountId)), nameof(ViewerBox.Id));
            visible = Expression.OrElse(visible, Expression.Equal(accountIdOf.Body, viewer));
        }

        return Expression.Lambda<Func<TRow, bool>>(visible, accountIdOf.Parameters);
    }

    public sealed record ViewerBox(string Id);

    /// <summary>Both predicates must hold; the right one is rewritten onto the left one's row parameter.</summary>
    public static Expression<Func<TRow, bool>> And<TRow>(Expression<Func<TRow, bool>> left, Expression<Func<TRow, bool>> right)
        => Expression.Lambda<Func<TRow, bool>>(
            Expression.AndAlso(left.Body, new ParameterSwap(right.Parameters[0], left.Parameters[0]).Visit(right.Body)),
            left.Parameters);

    private sealed class ParameterSwap(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }
}
