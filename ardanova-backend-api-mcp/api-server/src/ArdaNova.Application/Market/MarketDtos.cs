namespace ArdaNova.Application.Market;

/// <summary>One page of the platform-wide market read; pass <see cref="NextCursor"/> back to continue.</summary>
public sealed record MarketPageDto(IReadOnlyList<MarketRowDto> Items, string? NextCursor);

/// <summary>One visible project's token. See Market/AGENTS.md for the source of every field.</summary>
public sealed record MarketRowDto(
    MarketProjectDto Project,
    MarketTokenDto Token,
    MarketFundingDto Funding,
    int Holders,
    MarketActivityDto Activity,
    MarketQuoteDto? YourQuote,
    MarketTradingDto Trading,
    bool AmountsWithheld);

public sealed record MarketProjectDto(
    string Id,
    string Name,
    string Slug,
    IReadOnlyList<string> Categories,
    string Stage);

/// <param name="Symbol">The unit name the project's units are counted in.</param>
/// <param name="Allocated">Contributor + investor + founder units; null while amounts are withheld.</param>
/// <param name="Remaining">Total less allocated and burned; null while amounts are withheld.</param>
public sealed record MarketTokenDto(
    string Symbol,
    string Name,
    string Status,
    string Gate,
    int TotalSupply,
    int? Allocated,
    int? Remaining);

/// <param name="Raised">US dollars settled into the raise; null when the stored figure is unreadable.</param>
/// <param name="Target">The founder's declared ask in US dollars; null when none was declared.</param>
/// <param name="Percent">Raised over target; null without a target.</param>
/// <param name="LastMark">The highest of the 25/50/75/100 funding marks reached, or null.</param>
/// <param name="LastMarkAt">When that mark's card was recorded.</param>
/// <param name="MarkChange7d">Points of mark gained in the last 7 days; null until the token is 7 days old.</param>
/// <param name="OfferPerUnit">The declared primary-raise price in US dollars: ask over the sponsor partition. A project setting, not a trade.</param>
/// <param name="MarkHistory">Every recorded funding mark, oldest first; the only real time series a token has today.</param>
public sealed record MarketFundingDto(
    decimal? Raised,
    decimal? Target,
    double? Percent,
    int? LastMark,
    DateTime? LastMarkAt,
    int? MarkChange7d,
    IReadOnlyList<MarketMarkDto> MarkHistory,
    decimal? OfferPerUnit);

public sealed record MarketMarkDto(int Mark, DateTime At);

/// <param name="LastEventType">PostType of the latest significant event (launch, update, milestone, funding mark).</param>
public sealed record MarketActivityDto(
    string? LastEventType,
    DateTime? LastEventAt,
    int Events24h,
    int Events7d);

/// <summary>The VIEWER'S OWN latest sale-back quote per unit. Never another member's: a quote is a private request.</summary>
/// <param name="PerUnit">Quoted amount for one unit, in whole <paramref name="CurrencyCode"/>.</param>
public sealed record MarketQuoteDto(string CurrencyCode, decimal PerUnit, DateTime QuotedAt, DateTime ExpiresAt);

/// <summary>
/// Trade-derived figures. Null while the platform has no settled trade ledger (swap execution is refused
/// today), never zero.
/// </summary>
public sealed record MarketTradingDto(decimal? LastPrice, decimal? Volume24h, decimal? PriceChange24h)
{
    public static readonly MarketTradingDto Unavailable = new(null, null, null);
}

/// <summary>What a market read asks for; every field has a safe default.</summary>
public sealed record MarketPageRequest(
    string? ViewerId,
    bool ViewerIsAdmin,
    string? Sort = null,
    string? Category = null,
    string? Stage = null,
    string? Search = null,
    string? Cursor = null,
    int? Limit = null);

public static class MarketSorts
{
    public const string Activity = "activity";
    public const string Funding = "funding";
    public const string Holders = "holders";
    public const string Newest = "newest";

    public static readonly IReadOnlyList<string> All = [Activity, Funding, Holders, Newest];
}
