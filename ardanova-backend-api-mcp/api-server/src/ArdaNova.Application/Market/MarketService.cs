namespace ArdaNova.Application.Market;

using System.Globalization;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.Feed;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Domain.Policies;
using Microsoft.EntityFrameworkCore;

/// <summary>The platform-wide token market read: one row per token on a project the viewer may see.</summary>
public interface IMarketService
{
    Task<Result<MarketPageDto>> GetPageAsync(MarketPageRequest request, CancellationToken ct = default);
}

/// <inheritdoc/>
/// <remarks>See Market/AGENTS.md. Visibility is the projects list's own predicate, evaluated in the query.</remarks>
public sealed class MarketService : IMarketService
{
    public const int DefaultLimit = 25;
    public const int MaxLimit = 50;

    /// <summary>Fewer holders than this and no amount derived from their units is returned, only the count.</summary>
    public const int DisclosureFloor = 3;
    private const int MaxSearchLength = 100;

    /// <summary>The events that count as news about a token: launch, update, milestone and funding mark.</summary>
    private static readonly PostType[] SignificantTypes =
    [
        PostType.PROJECT_LAUNCHED,
        PostType.PROJECT_UPDATE,
        PostType.MILESTONE,
        PostType.FUNDING_PROGRESS,
    ];

    private readonly IRepository<Project> _projects;
    private readonly IRepository<Post> _posts;
    private readonly IRepository<PayoutSaleQuote> _quotes;
    private readonly TimeProvider _clock;

    public MarketService(
        IRepository<Project> projects,
        IRepository<Post> posts,
        IRepository<PayoutSaleQuote> quotes,
        TimeProvider clock)
    {
        _projects = projects;
        _posts = posts;
        _quotes = quotes;
        _clock = clock;
    }

    public async Task<Result<MarketPageDto>> GetPageAsync(MarketPageRequest request, CancellationToken ct = default)
    {
        var sort = string.IsNullOrWhiteSpace(request.Sort) ? MarketSorts.Activity : request.Sort.Trim().ToLowerInvariant();
        if (!MarketSorts.All.Contains(sort))
            return Result<MarketPageDto>.ValidationError($"Sort must be one of: {string.Join(", ", MarketSorts.All)}.");

        ProjectStatus? stage = null;
        if (!string.IsNullOrWhiteSpace(request.Stage))
        {
            if (!Enum.TryParse<ProjectStatus>(request.Stage.Trim(), ignoreCase: true, out var parsed)
                || !Enum.IsDefined(parsed))
                return Result<MarketPageDto>.ValidationError("That stage is not one of the project stages.");
            stage = parsed;
        }

        var search = request.Search?.Trim();
        if (search is { Length: > MaxSearchLength })
            return Result<MarketPageDto>.ValidationError($"Search can be at most {MaxSearchLength} characters.");

        MarketCursor? cursor = null;
        if (!string.IsNullOrWhiteSpace(request.Cursor))
        {
            if (!MarketCursor.TryDecode(request.Cursor, out cursor) || cursor!.Sort != sort)
                return Result<MarketPageDto>.ValidationError("That page position is not valid for this view. Start again from the first page.");
        }

        var limit = Math.Clamp(request.Limit ?? DefaultLimit, 1, MaxLimit);
        var now = _clock.GetUtcNow().UtcDateTime;
        var since24 = now.AddHours(-24);
        var since7 = now.AddDays(-7);

        // The projects list's own visibility rule: a draft is private to its creator, members and admins.
        var viewer = new ProjectViewer(request.ViewerId, request.ViewerIsAdmin);
        var projects = _projects.Query().AsNoTracking().Where(ProjectQueryFilters.VisibleTo(viewer));
        if (!string.IsNullOrWhiteSpace(request.Category))
            projects = projects.Where(ProjectQueryFilters.HasCategory(request.Category));
        if (stage is { } wantedStage)
            projects = projects.Where(project => project.status == wantedStage);

        var posts = _posts.Query().AsNoTracking()
            .Where(PostVisibilityPolicy.VisibleTo(request.ViewerId))
            .Where(post => SignificantTypes.Contains(post.type));

        var term = string.IsNullOrEmpty(search) ? null : search.ToLowerInvariant();
        var rows = from project in projects
                   from config in project.ProjectTokenConfigs
                   let holders = config.TokenBalances
                       .Where(balance => balance.balance > 0)
                       .Select(balance => balance.userId)
                       .Distinct()
                       .Count()
                   where term == null
                       || project.title.ToLower().Contains(term)
                       || config.unitName.ToLower().Contains(term)
                       || config.assetName.ToLower().Contains(term)
                   select new Row
                   {
                       ConfigId = config.id,
                       ProjectId = project.id,
                       ProjectTitle = project.title,
                       ProjectSlug = project.slug,
                       ProjectCategories = project.categories,
                       Stage = project.status,
                       UnitName = config.unitName,
                       AssetName = config.assetName,
                       TokenStatus = config.status,
                       Gate = config.gateStatus,
                       TotalSupply = config.totalSupply,
                       ContributorSupply = config.contributorSupply,
                       InvestorSupply = config.investorSupply,
                       FounderSupply = config.founderSupply,
                       BurnedSupply = config.burnedSupply,
                       FundingGoal = config.fundingGoal,
                       FundingRaised = config.fundingRaised,
                       ConfigCreatedAt = config.createdAt,
                       Holders = holders,
                       InvestorPartition = config.investorPartitionSupply,
                       LastEventAt = posts
                           .Where(post => post.projectId == project.id)
                           .Max(post => (DateTime?)post.createdAt),
                       // Funding percent as a sort key; -1 (no readable ask, or amounts withheld) sorts last.
                       PercentKey = holders >= DisclosureFloor && config.fundingGoal > 0 && config.fundingRaised >= 0
                           ? config.fundingRaised * 100.0 / config.fundingGoal
                           : -1.0,
                   };

        var keyed = rows.Select(row => new Keyed
        {
            Row = row,
            ActivityKey = row.LastEventAt ?? row.ConfigCreatedAt,
        });

        IQueryable<Keyed> ordered;
        if (sort == MarketSorts.Activity)
        {
            if (cursor is not null)
            {
                if (!cursor.TryTime(out var when))
                    return BadCursor();
                var id = cursor.Id;
                keyed = keyed.Where(k => k.ActivityKey < when
                    || (k.ActivityKey == when && string.Compare(k.Row.ConfigId, id) < 0));
            }
            ordered = keyed.OrderByDescending(k => k.ActivityKey).ThenByDescending(k => k.Row.ConfigId);
        }
        else if (sort == MarketSorts.Funding)
        {
            if (cursor is not null)
            {
                if (!cursor.TryNumber(out var percent))
                    return BadCursor();
                var id = cursor.Id;
                keyed = keyed.Where(k => k.Row.PercentKey < percent
                    || (k.Row.PercentKey == percent && string.Compare(k.Row.ConfigId, id) < 0));
            }
            ordered = keyed.OrderByDescending(k => k.Row.PercentKey).ThenByDescending(k => k.Row.ConfigId);
        }
        else if (sort == MarketSorts.Holders)
        {
            if (cursor is not null)
            {
                if (!cursor.TryCount(out var holders))
                    return BadCursor();
                var id = cursor.Id;
                keyed = keyed.Where(k => k.Row.Holders < holders
                    || (k.Row.Holders == holders && string.Compare(k.Row.ConfigId, id) < 0));
            }
            ordered = keyed.OrderByDescending(k => k.Row.Holders).ThenByDescending(k => k.Row.ConfigId);
        }
        else
        {
            if (cursor is not null)
            {
                if (!cursor.TryTime(out var when))
                    return BadCursor();
                var id = cursor.Id;
                keyed = keyed.Where(k => k.Row.ConfigCreatedAt < when
                    || (k.Row.ConfigCreatedAt == when && string.Compare(k.Row.ConfigId, id) < 0));
            }
            ordered = keyed.OrderByDescending(k => k.Row.ConfigCreatedAt).ThenByDescending(k => k.Row.ConfigId);
        }

        var fetched = await ordered.Take(limit + 1).ToListAsync(ct);
        var hasMore = fetched.Count > limit;
        var page = fetched.Take(limit).Select(k => k.Row).ToList();
        string? nextCursor = null;
        if (hasMore)
        {
            var last = fetched[limit - 1];
            nextCursor = new MarketCursor(sort, sort switch
            {
                MarketSorts.Activity => MarketCursor.KeyOf(last.ActivityKey),
                MarketSorts.Funding => MarketCursor.KeyOf(last.Row.PercentKey),
                MarketSorts.Holders => MarketCursor.KeyOf(last.Row.Holders),
                _ => MarketCursor.KeyOf(last.Row.ConfigCreatedAt),
            }, last.Row.ConfigId).Encode();
        }

        if (page.Count == 0)
            return Result<MarketPageDto>.Success(new MarketPageDto([], null));

        var facts = await ReadPageFactsAsync(page, posts, request.ViewerId, since24, since7, ct);
        var items = page.Select(row => ToDto(row, facts, since7)).ToList();
        return Result<MarketPageDto>.Success(new MarketPageDto(items, nextCursor));
    }

    private static Result<MarketPageDto> BadCursor()
        => Result<MarketPageDto>.ValidationError("That page position is not valid for this view. Start again from the first page.");

    /// <summary>The per-page aggregates: one grouped query each, never one per row.</summary>
    private async Task<PageFacts> ReadPageFactsAsync(
        IReadOnlyList<Row> page,
        IQueryable<Post> posts,
        string? viewerId,
        DateTime since24,
        DateTime since7,
        CancellationToken ct)
    {
        var projectIds = page.Select(row => row.ProjectId).ToList();
        var configIds = page.Select(row => row.ConfigId).ToList();

        var counts = await posts
            .Where(post => projectIds.Contains(post.projectId!) && post.createdAt >= since7)
            .GroupBy(post => post.projectId!)
            .Select(group => new
            {
                ProjectId = group.Key,
                Last24h = group.Count(post => post.createdAt >= since24),
                Last7d = group.Count(),
            })
            .ToListAsync(ct);

        var latestEvents = await posts
            .Where(post => projectIds.Contains(post.projectId!)
                && post.createdAt == posts.Where(other => other.projectId == post.projectId).Max(other => other.createdAt))
            .Select(post => new { ProjectId = post.projectId!, post.type, post.createdAt, post.id })
            .ToListAsync(ct);

        var marks = await posts
            .Where(post => projectIds.Contains(post.projectId!) && post.type == PostType.FUNDING_PROGRESS
                && post.sourceType == FeedSourceType.PROJECT_TOKEN_CONFIG)
            .Select(post => new { ProjectId = post.projectId!, post.sourceId, post.createdAt })
            .ToListAsync(ct);

        // Only the viewer's own quotes are ever read: a quote is one member's private request.
        var quotes = viewerId is null
            ? _quotes.Query().AsNoTracking().Where(quote => false)
            : _quotes.Query().AsNoTracking().Where(quote => quote.userId == viewerId);
        var latestQuotes = await quotes
            .Where(quote => configIds.Contains(quote.projectTokenConfigId)
                && quote.createdAt == quotes.Where(other => other.projectTokenConfigId == quote.projectTokenConfigId)
                    .Max(other => other.createdAt))
            .Select(quote => new
            {
                quote.id,
                quote.projectTokenConfigId,
                quote.currencyCode,
                quote.currencyDecimals,
                quote.sourceUnitAmount,
                quote.platformMinorUnits,
                quote.createdAt,
                quote.expiresAt,
            })
            .ToListAsync(ct);

        return new PageFacts(
            counts.ToDictionary(count => count.ProjectId, count => (count.Last24h, count.Last7d)),
            latestEvents
                .GroupBy(evt => evt.ProjectId)
                .ToDictionary(
                    group => group.Key,
                    group =>
                    {
                        var newest = group.OrderByDescending(evt => evt.id, StringComparer.Ordinal).First();
                        return (newest.type, newest.createdAt);
                    }),
            marks
                .Select(mark => (mark.ProjectId, Mark: MarkOf(mark.sourceId), mark.createdAt))
                .Where(mark => mark.Mark is not null)
                .GroupBy(mark => mark.ProjectId)
                .ToDictionary(group => group.Key, group => group.Select(mark => (mark.Mark!.Value, mark.createdAt)).ToList()),
            latestQuotes
                .GroupBy(quote => quote.projectTokenConfigId)
                .ToDictionary(
                    group => group.Key,
                    group => group.OrderByDescending(quote => quote.id, StringComparer.Ordinal)
                        .Select(quote => new QuoteFact(
                            quote.currencyCode, quote.currencyDecimals, quote.sourceUnitAmount,
                            quote.platformMinorUnits, quote.createdAt, quote.expiresAt))
                        .First()));
    }

    /// <summary>A funding envelope's sourceId is "{configId}:{25|50|75|100}".</summary>
    private static int? MarkOf(string? sourceId)
    {
        var separator = sourceId?.LastIndexOf(':') ?? -1;
        return separator > 0
            && int.TryParse(sourceId![(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var mark)
            && FeedProjectionRules.FundingThresholds.Contains(mark)
                ? mark
                : null;
    }

    private static MarketRowDto ToDto(Row row, PageFacts facts, DateTime since7)
    {
        var withheld = row.Holders < DisclosureFloor;
        var config = new ProjectTokenConfig { fundingGoal = row.FundingGoal, fundingRaised = row.FundingRaised };
        var readable = ProjectFundingLedger.TryRead(config, out var figures);
        int? lastMark = FeedProjectionRules.HighestFundingThreshold(row.FundingGoal, row.FundingRaised);
        if (withheld) lastMark = null;

        var marks = withheld ? [] : facts.Marks.GetValueOrDefault(row.ProjectId) ?? [];
        DateTime? lastMarkAt = lastMark is { } reached
            ? marks.Where(mark => mark.Mark == reached).Select(mark => (DateTime?)mark.At).Max()
            : null;
        // Only a token that already existed 7 days ago has a 7-day-old baseline to compare with.
        int? markChange = !withheld && row.ConfigCreatedAt <= since7
            ? (lastMark ?? 0) - marks.Where(mark => mark.At <= since7).Select(mark => mark.Mark).DefaultIfEmpty(0).Max()
            : null;

        var counts = facts.Counts.GetValueOrDefault(row.ProjectId);
        facts.LatestEvents.TryGetValue(row.ProjectId, out var latest);
        var hasEvent = facts.LatestEvents.ContainsKey(row.ProjectId);

        var allocated = row.ContributorSupply + row.InvestorSupply + row.FounderSupply;
        MarketQuoteDto? quote = null;
        if (facts.Quotes.TryGetValue(row.ConfigId, out var quoted) && quoted.Units > 0)
        {
            var scale = 1m;
            for (var place = 0; place < quoted.Decimals; place++)
                scale *= 10m;
            quote = new MarketQuoteDto(
                quoted.CurrencyCode, decimal.Round(quoted.MinorUnits / scale / quoted.Units, 6),
                Utc(quoted.QuotedAt), Utc(quoted.ExpiresAt));
        }

        return new MarketRowDto(
            new MarketProjectDto(
                row.ProjectId,
                row.ProjectTitle,
                row.ProjectSlug,
                row.ProjectCategories.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                row.Stage.ToString()),
            new MarketTokenDto(
                row.UnitName,
                row.AssetName,
                row.TokenStatus.ToString(),
                row.Gate.ToString(),
                row.TotalSupply,
                withheld ? null : allocated,
                withheld ? null : row.TotalSupply - allocated - row.BurnedSupply),
            new MarketFundingDto(
                !withheld && readable && !figures.RaisedIsBroken ? figures.RaisedUsd : null,
                readable && figures.GoalIsSet ? figures.GoalUsd : null,
                row.PercentKey >= 0 ? row.PercentKey : null,
                lastMark,
                lastMarkAt is { } markedAt ? Utc(markedAt) : null,
                markChange,
                marks.OrderBy(mark => mark.At).Select(mark => new MarketMarkDto(mark.Mark, Utc(mark.At))).ToList(),
                readable && figures.GoalIsSet && row.InvestorPartition > 0
                    ? decimal.Round(figures.GoalUsd / row.InvestorPartition, 4)
                    : null),
            row.Holders,
            new MarketActivityDto(
                hasEvent ? latest.Type.ToString() : null,
                hasEvent ? Utc(latest.At) : null,
                counts.Last24h,
                counts.Last7d),
            quote,
            MarketTradingDto.Unavailable,
            withheld);
    }

    /// <summary>Stored times are UTC; stamping the kind makes the wire form say so ("Z"), not read as local.</summary>
    private static DateTime Utc(DateTime stored) => DateTime.SpecifyKind(stored, DateTimeKind.Utc);

    private sealed class Row
    {
        public string ConfigId { get; set; } = "";
        public string ProjectId { get; set; } = "";
        public string ProjectTitle { get; set; } = "";
        public string ProjectSlug { get; set; } = "";
        public string ProjectCategories { get; set; } = "";
        public ProjectStatus Stage { get; set; }
        public string UnitName { get; set; } = "";
        public string AssetName { get; set; } = "";
        public ProjectTokenStatus TokenStatus { get; set; }
        public ProjectGateStatus Gate { get; set; }
        public int TotalSupply { get; set; }
        public int ContributorSupply { get; set; }
        public int InvestorSupply { get; set; }
        public int FounderSupply { get; set; }
        public int BurnedSupply { get; set; }
        public double FundingGoal { get; set; }
        public double FundingRaised { get; set; }
        public DateTime ConfigCreatedAt { get; set; }
        public int Holders { get; set; }
        public int InvestorPartition { get; set; }
        public DateTime? LastEventAt { get; set; }
        public double PercentKey { get; set; }
    }

    private sealed class Keyed
    {
        public Row Row { get; set; } = null!;
        public DateTime ActivityKey { get; set; }
    }

    private sealed record QuoteFact(
        string CurrencyCode, int Decimals, int Units, long MinorUnits, DateTime QuotedAt, DateTime ExpiresAt);

    private sealed record PageFacts(
        Dictionary<string, (int Last24h, int Last7d)> Counts,
        Dictionary<string, (PostType Type, DateTime At)> LatestEvents,
        Dictionary<string, List<(int Mark, DateTime At)>> Marks,
        Dictionary<string, QuoteFact> Quotes);
}
