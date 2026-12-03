namespace ArdaNova.Application.Feed;

using System.Linq.Expressions;
using System.Text.Json;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.Common.Results;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Tasks;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>The infinite ranked feed: home, or one project, guild or tag. See Feed/AGENTS.md §Paging.</summary>
public interface IFeedService
{
    /// <summary>One page for this viewer (null = signed out, PUBLIC only), continuing from an issued cursor.</summary>
    Task<Result<FeedPageDto>> GetPageAsync(FeedPageRequest request, CancellationToken ct = default);

    /// <summary>How many cards the viewer may read have moved since <c>asOf</c> (capped), for the "N updated" pill.</summary>
    Task<Result<FeedNewSinceDto>> CountNewSinceAsync(FeedNewSinceRequest request, CancellationToken ct = default);

    /// <summary>The feed post behind each listed object, with the social facts its card shows; one batched read per list page.</summary>
    Task<Result<FeedSocialPageDto>> GetSocialAsync(FeedSocialRequest request, CancellationToken ct = default);
}

/// <param name="Scope">"home" (default), "project:{id}", "guild:{id}" or "tag:{tag}".</param>
/// <param name="View">"all" (default), "needs-you", "following" or "mine"; changing it starts a new cursor.</param>
/// <param name="Kinds">Comma-separated subject kinds (TASK,PROJECT,...); unknown names are ignored; changing it starts a new cursor.</param>
public sealed record FeedPageRequest(
    string? ViewerId,
    string? Scope = null,
    string? Cursor = null,
    int? Limit = null,
    string? View = null,
    string? Kinds = null);

/// <param name="AsOf">The pinned time of the page being read (the cursor's asOf, or when the first page was fetched).</param>
/// <param name="Scope">The same scope, view and kinds as the feed on screen, so the count matches what a refetch would show.</param>
public sealed record FeedNewSinceRequest(
    string? ViewerId,
    DateTime AsOf,
    string? Scope = null,
    string? View = null,
    string? Kinds = null);

/// <inheritdoc/>
/// <remarks>
/// Home and tag scopes: ranked windows over a keyset - each page ranks the open window (the next
/// <see cref="WindowChunk"/> visible cards by recency, grown up to <see cref="MaxWindow"/> when caps leave a page short)
/// and serves it in rank order, so time decay is pinned by the cursor's asOf and no card is served twice. A project or
/// guild scope is one subject, read newest first. Visibility is re-applied on every read in every mode.
/// </remarks>
public sealed partial class FeedService : IFeedService
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 50;

    /// <summary>How many cards one window opening reads.</summary>
    public const int WindowChunk = 60;

    private const int NewSinceBucketSeconds = 10;
    private const int NewSinceCacheSeconds = 12;

    /// <summary>The most cards an open window holds before caps relax rather than the window growing again.</summary>
    public const int MaxWindow = 150;

    /// <summary>Re-plans per request (window growth, or refills after hydration dropped a vanished card).</summary>
    private const int MaxRounds = 12;

    private readonly IRepository<Post> _posts;
    private readonly IRepository<Project> _projects;
    private readonly IRepository<Guild> _guilds;
    private readonly IFeedSourceReader _sources;
    private readonly IFeedReadStore _reads;
    private readonly TimeProvider _clock;
    private readonly ILogger<FeedService> _logger;
    private readonly FeedRankingOptions _ranking;
    private readonly IMemoryCache? _cache;
    private readonly Settings.DirectoryOptions _directory;

    public FeedService(
        IRepository<Post> posts,
        IRepository<Project> projects,
        IRepository<Guild> guilds,
        IFeedSourceReader sources,
        IFeedReadStore reads,
        TimeProvider clock,
        ILogger<FeedService>? logger = null,
        FeedRankingOptions? ranking = null,
        IMemoryCache? cache = null,
        Settings.DirectoryOptions? directory = null)
    {
        _cache = cache;
        _directory = directory ?? Settings.DirectoryOptions.None;
        _ranking = ranking ?? FeedRankingOptions.Default;
        _posts = posts;
        _projects = projects;
        _guilds = guilds;
        _sources = sources;
        _reads = reads;
        _clock = clock;
        _logger = logger ?? NullLogger<FeedService>.Instance;
    }

    /// <inheritdoc/>
    public async Task<Result<FeedPageDto>> GetPageAsync(FeedPageRequest request, CancellationToken ct = default)
    {
        if (!FeedScope.TryParse(request.Scope, out var scope))
            return Result<FeedPageDto>.ValidationError(
                "Unknown feed scope; use home, project:{id}, guild:{id} or tag:{tag}");

        var filter = FeedFilter.Parse(request.View, request.Kinds);
        var cursorKey = CursorKeyOf(scope, filter);
        FeedCursor? cursor = null;
        if (!string.IsNullOrWhiteSpace(request.Cursor))
        {
            if (!FeedCursor.TryDecode(request.Cursor, out cursor))
                return Result<FeedPageDto>.ValidationError("This feed cursor was not issued by this feed");
            if (cursor!.Scope != cursorKey || cursor.Mode != scope.Mode)
                return Result<FeedPageDto>.ValidationError("This feed cursor belongs to a different feed");
        }

        var viewerId = string.IsNullOrWhiteSpace(request.ViewerId) ? null : request.ViewerId;
        if (!await ScopeIsVisibleAsync(scope, viewerId, ct))
            return Result<FeedPageDto>.NotFound($"{scope.Kind} {scope.Id} not found");

        // The personal views are about the viewer; a signed-out reader has none, so they get an empty feed, not the public one.
        if (viewerId is null && filter.View != FeedView.All)
            return Result<FeedPageDto>.Success(new FeedPageDto([], null));

        var limit = Math.Clamp(request.Limit ?? DefaultLimit, 1, MaxLimit);
        var now = _clock.GetUtcNow().UtcDateTime;
        // A cursor can only pin time back, never forward: a tampered asOf in the future reads as now.
        var asOf = cursor is not null && cursor.AsOf < now ? cursor.AsOf : now;

        var context = await BuildContextAsync(scope, filter, cursorKey, viewerId, asOf, ct);
        if (scope.Mode == FeedPagingMode.Recency)
            return Result<FeedPageDto>.Success(await RecencyPageAsync(context, cursor, limit, ct));

        var window = new Window(cursor);

        var (placements, cards, windowRows, vanished) = await AssemblePageAsync(context, window, limit, ct);

        foreach (var id in placements.Select(placement => placement.Card.Candidate.PostId).Concat(vanished))
            window.Served.Add(FeedCursor.Fingerprint(id));
        // An issued cursor's served set holds only this window's rows (<= MaxWindow + WindowChunk = 210 < MaxServed);
        // only a hand-made one can exceed it. Keeping the fingerprints of rows still in the window bounds it again
        // without skipping anything this viewer has not been served.
        if (window.Served.Count > FeedCursor.MaxServed)
            window.Served.IntersectWith(windowRows.Select(row => row.Fingerprint));
        var unserved = windowRows.Count(row => !window.Served.Contains(row.Fingerprint));
        if (unserved == 0)
        {
            // The window is spent: move below it with an empty served set.
            window.Top = window.Floor ?? window.Top;
            window.Floor = null;
            window.Served.Clear();
            if (!window.Exhausted)
                window.Exhausted = !await Below(context.Candidates, window.Top).AnyAsync(ct);
            unserved = 0;
        }

        var items = placements
            .Where(placement => cards.ContainsKey(placement.Card.Candidate.PostId))
            .Select(placement => cards[placement.Card.Candidate.PostId])
            .ToList();
        var nextCursor = unserved == 0 && window.Exhausted
            ? null
            : new FeedCursor(asOf, cursorKey, window.Top, window.Floor, window.Served, window.Exhausted).Encode();
        return Result<FeedPageDto>.Success(new FeedPageDto(items, nextCursor, DateTime.SpecifyKind(asOf, DateTimeKind.Utc)));
    }

    /// <inheritdoc/>
    public async Task<Result<FeedNewSinceDto>> CountNewSinceAsync(FeedNewSinceRequest request, CancellationToken ct = default)
    {
        if (!FeedScope.TryParse(request.Scope, out var scope))
            return Result<FeedNewSinceDto>.ValidationError(
                "Unknown feed scope; use home, project:{id}, guild:{id} or tag:{tag}");

        // The pill is a signed-in feature: a signed-out caller has no actor to rate-limit, so it costs nothing.
        var viewerId = string.IsNullOrWhiteSpace(request.ViewerId) ? null : request.ViewerId;
        if (viewerId is null)
            return Result<FeedNewSinceDto>.Success(new FeedNewSinceDto(0, false));

        var filter = FeedFilter.Parse(request.View, request.Kinds);
        // Short per-viewer cache so polling cannot multiply the gated read: keyed by viewer, scope, filter and a 10 s asOf bucket.
        var cacheKey = $"feed:new-since:{viewerId}:{scope.Key}:{filter.Key}:{request.AsOf.Ticks / TimeSpan.TicksPerSecond / NewSinceBucketSeconds}";
        if (_cache is not null && _cache.TryGetValue(cacheKey, out FeedNewSinceDto? cached) && cached is not null)
            return Result<FeedNewSinceDto>.Success(cached);

        if (!await ScopeIsVisibleAsync(scope, viewerId, ct))
            return Result<FeedNewSinceDto>.NotFound($"{scope.Kind} {scope.Id} not found");

        var now = _clock.GetUtcNow().UtcDateTime;
        var since = DateTime.SpecifyKind(request.AsOf, DateTimeKind.Utc);
        var context = await BuildContextAsync(scope, filter, CursorKeyOf(scope, filter), viewerId, now, ct);

        // The same read gate and scope as the feed; only the time bound differs: strictly after the pinned page, up to now.
        // Bounded: one extra row tells "99+" without counting the table.
        // SQL says what the gate lets through; the source re-read says what a page would actually serve. Only the latter
        // counts, so a card whose object just went private never signals (under-counting is fine, over-counting is not).
        var head = await context.Readable
            .Where(post => FeedSql.EffectiveAt(post.lastActivityAt, post.createdAt) > since && FeedSql.EffectiveAt(post.lastActivityAt, post.createdAt) <= now)
            .OrderByDescending(post => FeedSql.EffectiveAt(post.lastActivityAt, post.createdAt)).ThenByDescending(post => post.id)
            .Take(FeedNewSinceDto.Cap + 1)
            .Select(post => post.id)
            .ToListAsync(ct);
        var servable = 0;
        if (head.Count > 0)
        {
            var rows = await _posts.Query().AsNoTracking()
                .Where(post => head.Contains(post.id))
                .ReadableBy(viewerId)
                .Select(post => new HydrationRow
                {
                    Id = post.id,
                    Type = post.type,
                    SourceType = post.sourceType,
                    SourceId = post.sourceId,
                    AuthorId = post.authorId,
                    ProjectId = post.projectId,
                    GuildId = post.guildId,
                    OpportunityId = post.opportunityId,
                    EventId = post.eventId,
                    Visibility = post.visibility,
                    TaskId = post.taskId,
                    SubjectKind = post.subjectKind,
                    SubjectId = post.subjectId,
                })
                .ToListAsync(ct);
            var (_, _, live, _) = await ServableAsync(rows, ct);
            servable = (await ReadableObjectsAsync(context.ViewerId, live, ct)).Count;
        }

        var answer = new FeedNewSinceDto(Math.Min(servable, FeedNewSinceDto.Cap), servable >= FeedNewSinceDto.Cap);
        _cache?.Set(cacheKey, answer, TimeSpan.FromSeconds(NewSinceCacheSeconds));
        return Result<FeedNewSinceDto>.Success(answer);
    }

    private static string CursorKeyOf(FeedScope scope, FeedFilter filter)
        => filter.IsNone ? scope.Key : scope.Key + "|" + filter.Key;

    /// <summary>The viewer, vocabulary and gate-composed candidate query a page (or a new-since count) reads through.</summary>
    private async Task<PageContext> BuildContextAsync(
        FeedScope scope,
        FeedFilter filter,
        string cursorKey,
        string? viewerId,
        DateTime asOf,
        CancellationToken ct)
    {
        var terms = await _reads.ReadTaxonomyAsync(ct);
        var canon = FeedTopicCanon.Build(terms);
        var viewer = viewerId is null ? FeedViewer.Anonymous : ViewerFrom(viewerId, await _reads.ReadViewerAsync(viewerId, ct), canon);
        // A tag that names a SECTOR term (#construction) also reaches that sector's untagged cards.
        var tagSector = scope.Kind == FeedScopeKind.Tag && canon.Resolve(scope.Id!) is { Kind: TaxonomyKind.SECTOR } term
            ? term.Slug.ToUpperInvariant()
            : null;
        var readable = Readable(scope, viewerId, tagSector, filter, viewer, asOf);
        return new PageContext(scope, viewerId, viewer, canon, asOf, readable.Where(post => FeedSql.EffectiveAt(post.lastActivityAt, post.createdAt) <= asOf))
        {
            Readable = readable,
            CursorKey = cursorKey,
            TagSector = tagSector,
            SectorLabels = terms
                .Where(term => term.Kind == TaxonomyKind.SECTOR)
                .GroupBy(term => term.Slug.ToUpperInvariant())
                .ToDictionary(group => group.Key, group => group.First().Label, StringComparer.Ordinal),
        };
    }

    /// <summary>
    /// One project's or guild's own feed: newest first on a (createdAt, id) keyset - one subject, so no caps and no
    /// discovery. A card dropped at hydration is replaced from further down; the cursor is the last key examined.
    /// </summary>
    private async Task<FeedPageDto> RecencyPageAsync(PageContext context, FeedCursor? cursor, int limit, CancellationToken ct)
    {
        var items = new List<FeedCardDto>(limit);
        var after = cursor?.Top;
        var exhausted = cursor?.Exhausted ?? false;

        for (var round = 0; round < MaxRounds && items.Count < limit && !exhausted; round++)
        {
            var wanted = limit - items.Count;
            var rows = await Newest(Below(context.Candidates, after)).Take(wanted + 1).Select(ToRow).ToListAsync(ct);
            exhausted = rows.Count <= wanted;
            var batch = rows.Take(wanted).ToList();
            if (batch.Count == 0)
                break;
            await AttachTransitionsAsync(context, batch, ct);

            // The scope's own policy (PolicyFor: uncapped, no discovery) keeps every row, in recency order. A cap here
            // would thin the page AND skip the thinned rows, since the keyset below moves past the whole batch.
            var placements = FeedRanking.SelectPage(
                batch
                    .Select(row => FeedRanking.Rank(
                        row.ToCandidate(), context.Viewer, context.AsOf, context.Canon, home: false, ScopeReasonFor(context, row), _ranking))
                    .ToList(),
                PolicyFor(context.Scope, batch.Count));
            var cards = await HydrateAsync(context, placements, ct);
            items.AddRange(placements
                .Where(placement => cards.ContainsKey(placement.Card.Candidate.PostId))
                .Select(placement => cards[placement.Card.Candidate.PostId]));
            after = batch[^1].Key;
        }

        var nextCursor = exhausted
            ? null
            : new FeedCursor(context.AsOf, context.CursorKey, after, null, new HashSet<ulong>(), false, FeedPagingMode.Recency).Encode();
        return new FeedPageDto(items, nextCursor, DateTime.SpecifyKind(context.AsOf, DateTimeKind.Utc));
    }

    /// <summary>Rank the open window, fill a page under the caps, hydrate it; grow or refill until full or spent.</summary>
    private async Task<(IReadOnlyList<FeedPlacement> Placements, Dictionary<string, FeedCardDto> Cards, List<CandidateRow> WindowRows, HashSet<string> Vanished)>
        AssemblePageAsync(PageContext context, Window window, int limit, CancellationToken ct)
    {
        var policy = PolicyFor(context.Scope, limit);
        var cards = new Dictionary<string, FeedCardDto>(StringComparer.Ordinal);
        var vanished = new HashSet<string>(StringComparer.Ordinal);
        IReadOnlyList<FeedPlacement> placements = [];
        List<CandidateRow> windowRows = [];

        for (var round = 0; round < MaxRounds; round++)
        {
            if (window.Floor is null && !window.Exhausted)
                await OpenChunkAsync(context, window, ct);

            windowRows = await ReadWindowAsync(context, window, ct);
            var pool = windowRows
                .Where(row => !window.Served.Contains(row.Fingerprint) && !vanished.Contains(row.Id))
                .Select(row => FeedRanking.Rank(
                    row.ToCandidate(), context.Viewer, context.AsOf, context.Canon,
                    home: context.Scope.Kind == FeedScopeKind.Home, ScopeReasonFor(context, row), _ranking));
            var canGrow = !window.Exhausted && windowRows.Count < MaxWindow;
            // Caps relax only when nothing further exists to draw from; a full window that is not the end of the feed
            // returns a short page instead (owner rule; see Feed/AGENTS.md §Ranking).
            placements = FeedRanking.SelectPage(FeedRanking.Order(pool), policy with { RelaxCapsWhenShort = window.Exhausted });

            if (placements.Count < limit && canGrow)
            {
                await OpenChunkAsync(context, window, ct);
                continue;
            }

            var fresh = placements.Where(placement => !cards.ContainsKey(placement.Card.Candidate.PostId)).ToList();
            var hydrated = await HydrateAsync(context, fresh, ct);
            var dropped = 0;
            foreach (var placement in fresh)
            {
                var id = placement.Card.Candidate.PostId;
                if (hydrated.TryGetValue(id, out var card))
                    cards[id] = card;
                else if (vanished.Add(id))
                    dropped++;
            }

            // A card whose source vanished between projector cycles is dropped and the page refilled - the scroll goes on.
            if (dropped == 0)
                break;
        }

        return (placements, cards, windowRows, vanished);
    }

    /// <summary>Opens (or extends) the window by the next chunk of visible cards below it.</summary>
    private static async Task OpenChunkAsync(PageContext context, Window window, CancellationToken ct)
    {
        var rows = await Newest(Below(context.Candidates, window.Floor ?? window.Top))
            .Take(WindowChunk)
            .Select(ToRow)
            .ToListAsync(ct);
        if (rows.Count == 0)
        {
            window.Exhausted = true;
            return;
        }

        window.Floor = rows[^1].Key;
        if (rows.Count < WindowChunk)
            window.Exhausted = true;
    }

    /// <summary>Every visible card in [Floor, Top) - re-read each page, so visibility is today's, not the cursor's.</summary>
    private async Task<List<CandidateRow>> ReadWindowAsync(PageContext context, Window window, CancellationToken ct)
    {
        if (window.Floor is not { } floor)
            return [];

        var rows = await Newest(Below(AtOrAbove(context.Candidates, floor), window.Top))
            .Take(MaxWindow + WindowChunk)
            .Select(ToRow)
            .ToListAsync(ct);
        await AttachTransitionsAsync(context, rows, ct);
        return rows;
    }

    /// <summary>Counts each row's significant transitions inside the boost window ending at the page's asOf.</summary>
    private async Task AttachTransitionsAsync(PageContext context, List<CandidateRow> rows, CancellationToken ct)
    {
        if (rows.Count == 0)
            return;

        var counts = await _reads.ReadTransitionCountsAsync(
            rows.Select(row => row.Id).ToArray(), context.AsOf - _ranking.StateBoostWindow, context.AsOf, ct);
        foreach (var row in rows)
            row.RecentTransitions = counts.GetValueOrDefault(row.Id);
    }

    /// <summary>
    /// The cards this viewer may see right now, before any time bound: the shared post read gate (audience, project
    /// draft rule, retraction), the scope's filter, then the view and kinds. The gate comes first and the rest only
    /// narrow it; a tampered cursor narrows this too, nothing widens it.
    /// </summary>
    private IQueryable<Post> Readable(
        FeedScope scope, string? viewerId, string? tagSector, FeedFilter filter, FeedViewer viewer, DateTime asOf)
    {
        var posts = OnAReadableSubject(_posts.Query().AsNoTracking().ReadableBy(viewerId), viewerId);
        // Cards by a hidden account (Directory:HiddenAccountIdPrefixes) reach nobody but their author; only ever narrows.
        if (_directory.VisibleTo<Post>(post => post.authorId, viewerId) is { } notHidden)
            posts = posts.Where(notHidden);
        posts = scope.Kind switch
        {
            FeedScopeKind.Project => posts.Where(post => post.projectId == scope.Id),
            FeedScopeKind.Guild => posts.Where(post => post.guildId == scope.Id),
            FeedScopeKind.Tag => posts.Where(TaggedWith(scope.Id!, tagSector)),
            _ => posts,
        };
        return ApplyFilter(posts, filter, viewerId, viewer, asOf);
    }

    /// <summary>
    /// A PROJECT or TASK card is a candidate only while its object's project passes the project page rule for this viewer
    /// (a task with no project row fails closed). In the shared query, so a bump on an object the viewer cannot open never
    /// moves a rank, a keyset position or the new-since count.
    /// </summary>
    private IQueryable<Post> OnAReadableSubject(IQueryable<Post> posts, string? viewerId)
    {
        var projects = _projects.Query().Where(ProjectQueryFilters.VisibleTo(new ProjectViewer(viewerId, IsAdmin: false))).Select(project => project.id);
        var tasks = _reads.TaskIdsOnProjects(projects);
        // A moderated card (MODERATED not followed by a later MODERATION_LIFTED, FeedModeration.IsModerated) is held even
        // if the projector has not retracted it yet.
        posts = posts.Where(post => !post.FeedActivities.Any(held => held.kind == FeedActivityKinds.Moderated
            && !post.FeedActivities.Any(lifted => lifted.kind == FeedActivityKinds.ModerationLifted && lifted.occurredAt > held.occurredAt)));
        return posts.Where(post =>
            (post.subjectKind != FeedSubjectKind.PROJECT && post.subjectKind != FeedSubjectKind.TASK)
            || (post.subjectKind == FeedSubjectKind.PROJECT && post.subjectId != null && projects.Contains(post.subjectId))
            || (post.subjectKind == FeedSubjectKind.TASK && post.subjectId != null && tasks.Contains(post.subjectId)));
    }

    /// <summary>The view and subject-kind cut. A card with no subject yet reads as a NOTE.</summary>
    private IQueryable<Post> ApplyFilter(IQueryable<Post> posts, FeedFilter filter, string? viewerId, FeedViewer viewer, DateTime asOf)
    {
        if (filter.Kinds.Count > 0)
        {
            var kinds = filter.Kinds.ToArray();
            posts = posts.Where(post => kinds.Contains(post.subjectKind ?? FeedSubjectKind.NOTE));
        }

        if (filter.View == FeedView.All || viewerId is null)
            return posts;

        var me = viewerId;
        switch (filter.View)
        {
            case FeedView.Following:
            {
                var projects = viewer.FollowedProjects.Concat(viewer.MemberProjects).Distinct().ToArray();
                var guilds = viewer.FollowedGuilds.Concat(viewer.MemberGuilds).Distinct().ToArray();
                var people = viewer.FollowedPeople.ToArray();
                return posts.Where(post =>
                    (post.projectId != null && projects.Contains(post.projectId))
                    || (post.guildId != null && guilds.Contains(post.guildId))
                    || (post.subjectKind == FeedSubjectKind.PROJECT && post.subjectId != null && projects.Contains(post.subjectId))
                    || (post.subjectKind == FeedSubjectKind.GUILD && post.subjectId != null && guilds.Contains(post.subjectId))
                    || people.Contains(post.authorId));
            }

            case FeedView.Mine:
            {
                var objects = _reads.ObjectsOf(me);
                return posts.Where(post =>
                    post.authorId == me
                    || (post.projectId != null && objects.OwnedProjectIds.Contains(post.projectId))
                    || (post.guildId != null && objects.OwnedGuildIds.Contains(post.guildId))
                    || (post.opportunityId != null && objects.OwnedOpportunityIds.Contains(post.opportunityId))
                    || (post.eventId != null && objects.OwnedEventIds.Contains(post.eventId))
                    || (post.subjectKind == FeedSubjectKind.MEMBER && post.subjectId == me)
                    || (post.subjectKind == FeedSubjectKind.TASK && post.subjectId != null && objects.AssignedTaskIds.Contains(post.subjectId)));
            }

            case FeedView.NeedsYou:
            {
                var objects = _reads.ObjectsOf(me);
                var raised = _reads.RaisedPostIds(asOf - _ranking.StateBoostWindow, asOf);
                return posts.Where(post =>
                    (raised.Contains(post.id) && (
                        (post.projectId != null && objects.MemberProjectIds.Contains(post.projectId))
                        || (post.guildId != null && objects.MemberGuildIds.Contains(post.guildId))
                        || (post.opportunityId != null && objects.OwnedOpportunityIds.Contains(post.opportunityId))
                        || (post.eventId != null && objects.OwnedEventIds.Contains(post.eventId))
                        || (post.subjectKind == FeedSubjectKind.TASK && post.subjectId != null && objects.AssignedTaskIds.Contains(post.subjectId))))
                    || (post.subjectKind == FeedSubjectKind.TASK && post.subjectId != null && objects.ActionableTaskIds.Contains(post.subjectId)));
            }

            default:
                return posts;
        }
    }

    /// <summary>
    /// Array containment - Npgsql emits ARRAY[tag] &lt;@ hashtags, which Postgres commutes to hashtags @> ARRAY[tag]
    /// for the GIN index - or, for a tag naming a sector, a card whose project carries that sector code (whole-token,
    /// as ProjectQueryFilters.HasCategory). A plain hashtags.Contains(tag) would emit "= ANY", which GIN cannot serve.
    /// </summary>
    private static Expression<Func<Post, bool>> TaggedWith(string tag, string? sector)
    {
        var wanted = new[] { tag };
        if (sector is null)
            return post => wanted.All(candidate => post.hashtags.Contains(candidate));

        var needle = "," + sector + ",";
        return post => wanted.All(candidate => post.hashtags.Contains(candidate))
            || (post.Project != null && ("," + post.Project.categories + ",").Contains(needle));
    }

    /// <summary>A scoped feed answers a project or guild this viewer cannot see exactly as a missing one.</summary>
    private async Task<bool> ScopeIsVisibleAsync(FeedScope scope, string? viewerId, CancellationToken ct) => scope.Kind switch
    {
        FeedScopeKind.Project => await _projects.Query()
            .Where(project => project.id == scope.Id)
            .Where(ProjectQueryFilters.VisibleTo(new ProjectViewer(viewerId, IsAdmin: false)))
            .AnyAsync(ct),
        FeedScopeKind.Guild => await _guilds.Query().AnyAsync(guild => guild.id == scope.Id, ct),
        _ => true,
    };

    /// <summary>
    /// The cards that are still what they were when ranked: re-read through the read gate, and - for an envelope -
    /// its source still exists, still earns the card for the same audience and still points at the same rows (the
    /// projector's own Retain/TargetsOf). Anything else is left out; see Feed/AGENTS.md §Phase 2 defence in depth.
    /// </summary>
    private async Task<Dictionary<string, FeedCardDto>> HydrateAsync(
        PageContext context,
        IReadOnlyList<FeedPlacement> placements,
        CancellationToken ct)
    {
        var cards = new Dictionary<string, FeedCardDto>(StringComparer.Ordinal);
        if (placements.Count == 0)
            return cards;

        var ids = placements.Select(placement => placement.Card.Candidate.PostId).ToArray();
        var rows = (await _posts.Query().AsNoTracking()
                .Where(post => ids.Contains(post.id))
                .ReadableBy(context.ViewerId)
                .Select(post => new HydrationRow
                {
                    Id = post.id,
                    Type = post.type,
                    SourceType = post.sourceType,
                    SourceId = post.sourceId,
                    AuthorId = post.authorId,
                    ProjectId = post.projectId,
                    GuildId = post.guildId,
                    OpportunityId = post.opportunityId,
                    EventId = post.eventId,
                    Visibility = post.visibility,
                    Title = post.title,
                    Content = post.content,
                    Metadata = post.metadata,
                    Hashtags = post.hashtags,
                    Likes = post.likesCount,
                    Comments = post.commentsCount,
                    Shares = post.sharesCount,
                    CreatedAt = post.createdAt,
                    TaskId = post.taskId,
                    SubjectKind = post.subjectKind,
                    SubjectId = post.subjectId,
                    LastActivityAt = post.lastActivityAt,
                    ActivityState = post.activityState,
                    ActivityCount = post.activityCount,
                    Snapshot = post.snapshot,
                })
                .ToListAsync(ct))
            .ToDictionary(row => row.Id, StringComparer.Ordinal);

        var (sources, helpTasks, live, subjects) = await ServableAsync(rows.Values, ct);
        if (live.Count == 0)
            return cards;
        var liveIds = live.Select(row => row.Id).ToHashSet(StringComparer.Ordinal);

        var reasonIds = placements.SelectMany(placement => placement.Card.Reasons).ToList();
        var names = await _reads.ReadNamesAsync(new FeedNameRequest(
            live.Select(row => row.ProjectId).Concat(IdsAbout(reasonIds, FeedReasonSubject.Project)).OfType<string>().ToHashSet(),
            live.Select(row => row.GuildId).Concat(IdsAbout(reasonIds, FeedReasonSubject.Guild)).OfType<string>().ToHashSet(),
            live.Select(row => row.OpportunityId).OfType<string>().ToHashSet(),
            live.Select(row => row.EventId).OfType<string>().ToHashSet(),
            live.Select(row => row.AuthorId).Concat(IdsAbout(reasonIds, FeedReasonSubject.Person)).OfType<string>().ToHashSet()), ct);
        var threadReplies = await ThreadRepliesAsync(live, ct);
        var sectorLabels = context.SectorLabels;
        var objectReadable = await ReadableObjectsAsync(context.ViewerId, live, ct);
        var activity = await ActivityAsync(objectReadable, ct);
        var askedTasks = await AskedTasksAsync(live, objectReadable, activity, context.ViewerId, ct);

        // Detail and tag labels: one batched read each per page, only for cards that are live and whose object is readable.
        var details = await DetailsAsync(live.Where(row => objectReadable.Contains(row.Id)).ToList(), ct);
        var tags = await TagsAsync(live, ct);

        foreach (var placement in placements)
        {
            if (!rows.TryGetValue(placement.Card.Candidate.PostId, out var row) || !liveIds.Contains(row.Id))
                continue;
            // A help request is an activity on the TASK card; a legacy HELP_WANTED post still carries its own task.
            var asked = askedTasks.GetValueOrDefault(row.Id);
            var card = ToCard(
                row, SourceOf(row, sources), HelpTaskOf(row, helpTasks) ?? asked?.Task, placement, names, threadReplies, sectorLabels,
                context.Viewer, asked?.AskerId);
            if (asked is { AskerId: { } askerId, AskerName: { } askerName } && card.Task is not null)
                card = card with { Task = card.Task with { AskedBy = new FeedAskerDto(askerId, askerName) } };
            if (IsSubjectOnly(row) && row.SubjectId is { } subjectId && subjects.GetValueOrDefault((row.SubjectKind!.Value, subjectId)) is MemberSource member)
            {
                // Public profile fields only, from the re-read account: display name, avatar (the author), headline.
                var headline = FeedProjectionRules.HeadlineOf(member.Bio);
                card = card with
                {
                    Title = member.Name?.Trim(),
                    Body = headline ?? card.Body,
                    BodyIsUserWritten = headline is not null,
                };
            }

            var readable = objectReadable.Contains(row.Id);
            card = card with
            {
                Subject = new FeedSubjectDto((row.SubjectKind ?? FeedSubjectKind.NOTE).ToString(), row.SubjectId ?? row.Id),
                State = readable ? StateOf(row, activity.GetValueOrDefault(row.Id), context.ViewerId) : null,
                Activity = readable
                    ? ActivityOf(row, activity.GetValueOrDefault(row.Id), context.ViewerId)
                    : new FeedActivityDto(0, []),
                Priority = readable && placement.Card.Candidate.RecentTransitions > 0 ? FeedPriority.Raised : FeedPriority.Normal,
                // A state reason names the object's state, so it goes with it.
                Reasons = readable
                    ? card.Reasons
                    : card.Reasons.Where(reason => reason.Kind != nameof(FeedReasonKind.StateChanged)).ToList(),
            };
            var detail = details.GetValueOrDefault(row.Id);
            if (IsSubjectOnly(row) && row.SubjectKind == FeedSubjectKind.MEMBER && row.SubjectId is { } memberId
                && subjects.GetValueOrDefault((FeedSubjectKind.MEMBER, memberId)) is MemberSource profile)
                detail = new FeedDetailDto(Member: new FeedMemberDetailDto(FeedProjectionRules.HeadlineOf(profile.Bio)));
            cards[row.Id] = card with
            {
                Detail = detail,
                Tags = row.Hashtags.Where(tags.ContainsKey).Select(slug => tags[slug]).ToList(),
            };
        }

        return cards;
    }

    private async Task<IReadOnlyDictionary<string, FeedDetailDto>> DetailsAsync(IReadOnlyList<HydrationRow> rows, CancellationToken ct)
    {
        var requests = rows
            .Where(row => row.SubjectKind is FeedSubjectKind.PRODUCT or FeedSubjectKind.PROPOSAL or FeedSubjectKind.OPPORTUNITY or FeedSubjectKind.EVENT or FeedSubjectKind.PROJECT or FeedSubjectKind.GUILD
                          && row.SubjectId is not null)
            .Select(row => new FeedDetailRequest(row.Id, row.SubjectKind!.Value, row.SubjectId!))
            .ToList();
        if (requests.Count == 0)
            return new Dictionary<string, FeedDetailDto>();
        try
        {
            return await _reads.ReadDetailsAsync(requests, ct);
        }
        catch (Exception failure) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(failure, "Feed: reading card details failed; cards were drawn without them.");
            return new Dictionary<string, FeedDetailDto>();
        }
    }

    private async Task<IReadOnlyDictionary<string, FeedTagDto>> TagsAsync(IReadOnlyList<HydrationRow> rows, CancellationToken ct)
    {
        var slugs = rows.SelectMany(row => row.Hashtags).Distinct(StringComparer.Ordinal).ToList();
        if (slugs.Count == 0)
            return new Dictionary<string, FeedTagDto>();
        try
        {
            return await _reads.ReadTagsAsync(slugs, ct);
        }
        catch (Exception failure) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(failure, "Feed: reading tag labels failed; cards were drawn without them.");
            return new Dictionary<string, FeedTagDto>();
        }
    }

    /// <summary>
    /// The page's rows whose OBJECT the viewer may read, so state and activity are never shown beyond it. The card
    /// already passed the read gate; a PROJECT or TASK subject is additionally checked against its project's own page
    /// rule, and an unresolvable one (a deleted task) fails closed. Other kinds inherit the card's audience.
    /// </summary>
    private async Task<HashSet<string>> ReadableObjectsAsync(string? viewerId, IReadOnlyList<HydrationRow> rows, CancellationToken ct)
    {
        var readable = rows.Where(row => !HangsOffAProject(row.SubjectKind))
            .Select(row => row.Id)
            .ToHashSet(StringComparer.Ordinal);
        var withProject = rows
            .Where(row => HangsOffAProject(row.SubjectKind) && row.SubjectId is not null)
            .ToList();
        if (withProject.Count == 0)
            return readable;

        try
        {
            var projectOf = await _reads.ReadSubjectProjectsAsync(
                withProject.Select(row => (row.SubjectKind!.Value, row.SubjectId!)).Distinct().ToArray(), ct);
            var projectIds = projectOf.Values.Distinct().ToArray();
            var visible = (await _projects.Query()
                    .Where(project => projectIds.Contains(project.id))
                    .Where(ProjectQueryFilters.VisibleTo(new ProjectViewer(viewerId, IsAdmin: false)))
                    .Select(project => project.id)
                    .ToListAsync(ct))
                .ToHashSet(StringComparer.Ordinal);
            foreach (var row in withProject)
            {
                // "" = the object has no project (a guild's event): the card's own audience is all there is to check.
                if (projectOf.TryGetValue((row.SubjectKind!.Value, row.SubjectId!), out var projectId) && (projectId.Length == 0 || visible.Contains(projectId)))
                    readable.Add(row.Id);
            }
        }
        catch (Exception failure) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(failure, "Feed: checking the objects behind cards failed; their state and activity were left out.");
        }

        return readable;
    }

    private static bool HangsOffAProject(FeedSubjectKind? kind)
        => kind is FeedSubjectKind.PROJECT or FeedSubjectKind.TASK or FeedSubjectKind.OPPORTUNITY or FeedSubjectKind.EVENT
            or FeedSubjectKind.PROPOSAL or FeedSubjectKind.PRODUCT;

    private async Task<IReadOnlyDictionary<string, FeedPostActivity>> ActivityAsync(IReadOnlySet<string> postIds, CancellationToken ct)
    {
        if (postIds.Count == 0)
            return new Dictionary<string, FeedPostActivity>();
        try
        {
            return await _reads.ReadActivityAsync(postIds.ToArray(), ct);
        }
        catch (Exception failure) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(failure, "Feed: reading card activity failed; cards were drawn without it.");
            return new Dictionary<string, FeedPostActivity>();
        }
    }

    /// <summary>The state chip: the card's own activityState, labelled, dated and attributed from its newest transition.</summary>
    private static FeedStateDto? StateOf(HydrationRow row, FeedPostActivity? activity, string? viewerId)
    {
        if (string.IsNullOrWhiteSpace(row.ActivityState))
            return null;

        var transition = activity?.LatestTransition is { } latest
            && string.Equals(latest.State, row.ActivityState, StringComparison.Ordinal)
                ? latest
                : null;
        return new FeedStateDto(
            row.ActivityState,
            FeedReasonText.Humanize(row.ActivityState),
            transition?.OccurredAt ?? Utc(row.LastActivityAt ?? row.CreatedAt),
            transition is null ? null : ActorNameFor(viewerId, transition));
    }

    /// <summary>
    /// One activity row as the viewer may read it. Only SHARED and INTRODUCED rows carry words (<c>text</c>, or <c>state</c> on rows
    /// written before the column), and their <c>state</c> is never shown (it may be those words); withdrawn words yield null. A
    /// MODERATED row, its reason and its moderator never get here: they are excluded from the read (FeedActivityRules.Hidden).
    /// </summary>
    private static FeedActivityItemDto ActivityItemOf(FeedActivityRow item, string? viewerId)
    {
        var words = item.Kind is FeedPublishService.SharedKind or FeedPublishService.IntroducedKind;
        return new FeedActivityItemDto(
            item.Kind,
            words ? null : item.State,
            ActorNameFor(viewerId, item),
            item.OccurredAt,
            words ? FeedActivityText.Of(item.Kind, item.Text, item.State) : null);
    }

    private static FeedActivityDto ActivityOf(HydrationRow row, FeedPostActivity? activity, string? viewerId)
    {
        var latest = (activity?.Latest ?? [])
            .Select(item => ActivityItemOf(item, viewerId))
            .ToList();
        // Visible rows only: the stored counter also counts moderation and withdrawn-help rows.
        return new FeedActivityDto(Math.Max(activity?.VisibleCount ?? 0, latest.Count), latest);
    }

    /// <summary>
    /// The one names rule, for every person's name on a card except its author: a signed-out reader gets none, a signed-in reader
    /// gets the name where that person's profile is visible to them (today: any signed-in member). The single place to change
    /// when a profile-visibility setting exists; applies to state.actorName, activity.latest[*].actorName, task.askedBy and
    /// task.assigneeName. The card's own author name is the card itself and is unchanged (Feed/AGENTS.md section S4).
    /// </summary>
    private static string? NameVisibleTo(string? viewerId, string? name)
        => viewerId is not null && !string.IsNullOrWhiteSpace(name) ? name : null;

    private static string? ActorNameFor(string? viewerId, FeedActivityRow activity)
        => activity.ActorId is not null ? NameVisibleTo(viewerId, activity.ActorName) : null;

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    /// <summary>
    /// The rows that may still be served: the source re-read, its audience and targets unchanged, a help ask's task on its
    /// own project. Fail closed with no exception: a source that cannot be re-read (error, missing row) drops its card for
    /// this request. Shared by hydration and the new-since count, so the pill never counts what a page would not serve.
    /// </summary>
    private async Task<(Dictionary<FeedSourceKey, FeedSource> Sources, IReadOnlyDictionary<string, FeedHelpTask> HelpTasks, List<HydrationRow> Live, Dictionary<(FeedSubjectKind Kind, string Id), FeedSubjectSource> Subjects)>
        ServableAsync(IReadOnlyCollection<HydrationRow> rows, CancellationToken ct)
    {
        var (sources, _) = await CurrentSourcesAsync(rows, ct);
        var subjects = await CurrentSubjectsAsync(rows, ct);
        var helpTasks = await HelpTasksAsync(rows, ct);
        var existing = await ExistingSubjectsAsync(rows, ct);
        var live = rows
            .Where(row => IsSubjectOnly(row) ? StillEarnsItsSubjectCard(row, subjects) : StillEarnsItsCard(row, SourceOf(row, sources)))
            .Where(row => !NeedsItsObject(row) || existing.Contains((row.SubjectKind!.Value, row.SubjectId!)))
            .Where(row => row.Type != PostType.HELP_WANTED || HelpTaskOf(row, helpTasks) is not null)
            .ToList();
        return (sources, helpTasks, live, subjects);
    }

    /// <summary>A card with no source row to re-read (a published one) about a project, task, opportunity, event or guild: that object must still exist.</summary>
    private static bool NeedsItsObject(HydrationRow row)
        => row.SourceKey is null && !IsSubjectOnly(row) && row.SubjectId is not null
           && row.SubjectKind is FeedSubjectKind.PROJECT or FeedSubjectKind.TASK or FeedSubjectKind.OPPORTUNITY or FeedSubjectKind.EVENT or FeedSubjectKind.GUILD;

    /// <summary>The objects behind the page's sourceless cards that still exist; a failed read yields none, so those cards are left out (fail closed).</summary>
    private async Task<IReadOnlySet<(FeedSubjectKind Kind, string Id)>> ExistingSubjectsAsync(IEnumerable<HydrationRow> rows, CancellationToken ct)
    {
        var wanted = rows.Where(NeedsItsObject).Select(row => (row.SubjectKind!.Value, row.SubjectId!)).Distinct().ToArray();
        if (wanted.Length == 0)
            return new HashSet<(FeedSubjectKind Kind, string Id)>();
        try
        {
            return await _reads.ReadExistingSubjectsAsync(wanted, ct);
        }
        catch (Exception failure) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(failure, "Feed: checking that the objects behind cards still exist failed; those cards were left out.");
            return new HashSet<(FeedSubjectKind Kind, string Id)>();
        }
    }

    /// <summary>MEMBER, PROPOSAL and PRODUCT cards have no source type: they are found, and re-read, by subject alone.</summary>
    private static bool IsSubjectOnly(HydrationRow row)
        => row.SourceType is null && row.SubjectKind is FeedSubjectKind.MEMBER or FeedSubjectKind.PROPOSAL or FeedSubjectKind.PRODUCT;

    /// <summary>The current subject rows of the page's subject-only cards; an unreadable kind is absent, so its cards are dropped.</summary>
    private async Task<Dictionary<(FeedSubjectKind Kind, string Id), FeedSubjectSource>> CurrentSubjectsAsync(
        IEnumerable<HydrationRow> rows,
        CancellationToken ct)
    {
        var current = new Dictionary<(FeedSubjectKind Kind, string Id), FeedSubjectSource>();
        foreach (var kind in rows.Where(row => IsSubjectOnly(row) && row.SubjectId is not null).GroupBy(row => row.SubjectKind!.Value))
        {
            try
            {
                foreach (var source in await _sources.ReadSubjectsByIdsAsync(kind.Key, kind.Select(row => row.SubjectId!).Distinct().ToList(), ct))
                    current[(kind.Key, source.Id)] = source;
            }
            catch (Exception failure) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(failure, "Feed: reading {SubjectKind} subjects for hydration failed; their cards were left out.", kind.Key);
            }
        }

        return current;
    }

    /// <summary>A subject-only card stays while its subject still exists, still earns the same audience and points at the same rows.</summary>
    private static bool StillEarnsItsSubjectCard(HydrationRow row, IReadOnlyDictionary<(FeedSubjectKind Kind, string Id), FeedSubjectSource> subjects)
        => row.SubjectId is { } id
           && subjects.TryGetValue((row.SubjectKind!.Value, id), out var source)
           && FeedProjectionRules.Retain(source) == row.Visibility
           && FeedProjectionRules.TargetsOf(source) == new FeedEnvelopeTargets(row.ProjectId, row.GuildId, row.OpportunityId, row.EventId);

    private sealed record AskedTask(FeedHelpTask Task, string? AskerId, string? AskerName);

    /// <summary>
    /// The tasks of TASK cards that carry a HELP_REQUESTED activity (the viewer may read the object), with who asked. The task
    /// must sit on the card's own project, as for a legacy ask, so its assignee reaches only who may see that project.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, AskedTask>> AskedTasksAsync(
        IReadOnlyList<HydrationRow> live,
        IReadOnlySet<string> objectReadable,
        IReadOnlyDictionary<string, FeedPostActivity> activity,
        string? viewerId,
        CancellationToken ct)
    {
        var asking = live
            .Where(row => row.Type != PostType.HELP_WANTED && row.SubjectKind == FeedSubjectKind.TASK && row.SubjectId is not null
                          && objectReadable.Contains(row.Id) && activity.GetValueOrDefault(row.Id)?.HelpRequest is not null)
            .ToList();
        var result = new Dictionary<string, AskedTask>(StringComparer.Ordinal);
        if (asking.Count == 0)
            return result;

        var tasks = await ReadTasksAsync(asking.Select(row => row.SubjectId!).Distinct(StringComparer.Ordinal).ToList(), ct);
        foreach (var row in asking)
        {
            // snapshot.helpWanted (public ask exists and the task is not done) switching off wins over a stale request row.
            if (HelpWantedFlag(row.Snapshot) != false && tasks.TryGetValue(row.SubjectId!, out var task) && task.ProjectId == row.ProjectId)
                result[row.Id] = new AskedTask(task, activity[row.Id].HelpRequest!.ActorId, ActorNameFor(viewerId, activity[row.Id].HelpRequest!));
        }

        return result;
    }

    /// <summary>The card snapshot's helpWanted flag, only read for a card whose object was just re-read and is readable; null when absent.</summary>
    private static bool? HelpWantedFlag(string? snapshot)
    {
        if (string.IsNullOrWhiteSpace(snapshot))
            return null;
        try
        {
            using var document = JsonDocument.Parse(snapshot);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("helpWanted", out var flag)
                && flag.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? flag.GetBoolean()
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<IReadOnlyDictionary<string, FeedHelpTask>> ReadTasksAsync(IReadOnlyCollection<string> taskIds, CancellationToken ct)
    {
        try
        {
            return await _reads.ReadHelpTasksAsync(taskIds, ct);
        }
        catch (Exception failure) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(failure, "Feed: reading tasks for help requests failed; those cards were drawn without them.");
            return new Dictionary<string, FeedHelpTask>();
        }
    }

    /// <summary>The tasks this page's HELP_WANTED rows ask for, by task id; a failed read leaves those cards out.</summary>
    private async Task<IReadOnlyDictionary<string, FeedHelpTask>> HelpTasksAsync(
        IEnumerable<HydrationRow> rows,
        CancellationToken ct)
    {
        var taskIds = rows
            .Where(row => row.Type == PostType.HELP_WANTED && row.TaskId is not null)
            .Select(row => row.TaskId!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (taskIds.Count == 0)
            return new Dictionary<string, FeedHelpTask>();

        try
        {
            return await _reads.ReadHelpTasksAsync(taskIds, ct);
        }
        catch (Exception failure) when (!ct.IsCancellationRequested)
        {
            // Fail closed, like a source kind whose read throws: the asks are left out of this page only.
            _logger.LogWarning(failure, "Feed: reading help-wanted tasks for hydration failed; their cards were left out.");
            return new Dictionary<string, FeedHelpTask>();
        }
    }

    /// <summary>
    /// A HELP_WANTED card's task while it still earns the card: the task exists (its FK nulls taskId on delete) and sits
    /// on the card's own project - the one the read gate just checked - so its facts reach only who may see that project.
    /// </summary>
    private static FeedHelpTask? HelpTaskOf(HydrationRow row, IReadOnlyDictionary<string, FeedHelpTask> tasks)
        => row.Type == PostType.HELP_WANTED
           && row.TaskId is { } taskId
           && tasks.TryGetValue(taskId, out var task)
           && task.ProjectId == row.ProjectId
            ? task
            : null;

    /// <summary>An envelope's current source row (a funding key "{config}:{mark}" names the config row).</summary>
    private static FeedSource? SourceOf(HydrationRow row, IReadOnlyDictionary<FeedSourceKey, FeedSource> sources)
        => row.SourceKey is { } key
            ? sources.GetValueOrDefault(new FeedSourceKey(key.SourceType, FeedProjectionRules.RowIdOf(key)))
            : null;

    /// <summary>The current source row of each envelope, keyed by its (sourceType, row id); unreadable kinds are absent.</summary>
    private async Task<(Dictionary<FeedSourceKey, FeedSource> Current, HashSet<FeedSourceType> Unreadable)> CurrentSourcesAsync(
        IEnumerable<HydrationRow> rows,
        CancellationToken ct)
    {
        var current = new Dictionary<FeedSourceKey, FeedSource>();
        var unreadable = new HashSet<FeedSourceType>();
        foreach (var kind in rows.Where(row => row.SourceKey is not null).GroupBy(row => row.SourceKey!.Value.SourceType))
        {
            var rowIds = kind.Select(row => FeedProjectionRules.RowIdOf(row.SourceKey!.Value)).Distinct().ToList();
            try
            {
                foreach (var source in await _sources.ReadByIdsAsync(kind.Key, rowIds, ct))
                    current[new FeedSourceKey(kind.Key, source.Id)] = source;
            }
            catch (Exception failure) when (!ct.IsCancellationRequested)
            {
                // Fail closed: a card whose source cannot be read right now is left out of this page.
                _logger.LogWarning(failure, "Feed: reading {SourceKind} sources for hydration failed; their cards were left out.", kind.Key);
                unreadable.Add(kind.Key);
            }
        }

        return (current, unreadable);
    }

    private static bool StillEarnsItsCard(HydrationRow row, FeedSource? source)
    {
        if (row.SourceKey is null)
            return true;
        if (source is null)
            return false;

        // At most as visible as its source: a narrower (or no) audience than the stored one means the next cycle
        // will change the card, so until then it is not shown at all.
        return FeedProjectionRules.Retain(source) == row.Visibility
            && FeedProjectionRules.TargetsOf(source) == new FeedEnvelopeTargets(row.ProjectId, row.GuildId, row.OpportunityId, row.EventId);
    }

    private async Task<Dictionary<string, int>> ThreadRepliesAsync(IReadOnlyList<HydrationRow> rows, CancellationToken ct)
    {
        var replies = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var kind in new[] { FeedSourceType.PROJECT_COMMENT, FeedSourceType.OPPORTUNITY_COMMENT })
        {
            var roots = rows.Where(row => row.SourceType == kind && row.SourceId is not null).Select(row => row.SourceId!).ToList();
            if (roots.Count == 0)
                continue;
            foreach (var (root, count) in await _reads.ReadThreadReplyCountsAsync(kind, roots, ct))
                replies[root] = count;
        }

        return replies;
    }

    private static FeedCardDto ToCard(
        HydrationRow row,
        FeedSource? source,
        FeedHelpTask? task,
        FeedPlacement placement,
        FeedNames names,
        IReadOnlyDictionary<string, int> threadReplies,
        IReadOnlyDictionary<string, string> sectorLabels,
        FeedViewer viewer,
        string? askerId = null)
    {
        // A person's post IS their words; an envelope shows its source's live words when a person wrote them.
        var (body, userWritten) = row.SourceType is null ? (row.Content, true)
            : source?.Body is { } words ? (words, true)
            : (row.Content, false);
        var replies = row.Type == PostType.DISCUSSION && row.SourceId is not null
            ? threadReplies.GetValueOrDefault(row.SourceId)
            : row.Comments;
        var author = names.People.GetValueOrDefault(row.AuthorId);

        return new FeedCardDto(
            row.Id,
            row.Type.ToString(),
            row.SourceType?.ToString(),
            row.CreatedAt,
            new FeedPersonDto(row.AuthorId, author?.Name, author?.Image),
            row.Title,
            body,
            userWritten,
            row.Hashtags,
            row.ProjectId is { } projectId && names.Projects.TryGetValue(projectId, out var project)
                ? new FeedProjectSummaryDto(project.Id, project.Title, project.Slug, project.Summary, project.Sectors)
                : null,
            row.GuildId is { } guildId && names.Guilds.TryGetValue(guildId, out var guild)
                ? new FeedGuildSummaryDto(guild.Id, guild.Name, guild.Slug)
                : null,
            row.OpportunityId is { } opportunityId && names.Opportunities.TryGetValue(opportunityId, out var opportunity)
                ? new FeedLinkDto(opportunity.Id, opportunity.Title, opportunity.Slug)
                : null,
            row.EventId is { } eventId && names.Events.TryGetValue(eventId, out var evt)
                ? new FeedEventSummaryDto(evt.Id, evt.Title, evt.StartsAt)
                : null,
            row.Type == PostType.FUNDING_PROGRESS ? FundingOf(row.Metadata) : null,
            row.Type == PostType.DISCUSSION ? ThreadOf(row.Metadata) : null,
            new FeedCountersDto(row.Likes, replies, row.Shares),
            RelationOf(viewer, askerId ?? row.AuthorId, row.ProjectId, row.GuildId, task),
            placement.Card.IsDiscovery,
            placement.Card.Reasons
                .Select(reason => new FeedReasonDto(
                    reason.Kind.ToString(),
                    FeedReasonText.Render(reason, names, sectorLabels),
                    reason.About?.ToString().ToUpperInvariant(),
                    reason.AboutId))
                .ToList(),
            task is null ? null : new FeedTaskDto(task.Id, task.State.ToString(), NameVisibleTo(viewer.UserId, task.AssigneeName), Paid: task.EquityReward is > 0m),
            Media: row.SourceType is null ? FeedPostMedia.Read(row.Metadata, row.AuthorId) : null);
    }

    /// <summary>
    /// The reader's standing toward the card's subject. CanClaim is the claim write's own rule (TaskClaimRule), with
    /// membership of the TASK's project - never a guild - as the claim route checks it, and never on the reader's own
    /// ask (a card-level choice only: the claim route still lets an asker take their task; AGENTS.md §Help wanted).
    /// </summary>
    private static FeedViewerRelationDto RelationOf(
        FeedViewer viewer,
        string authorId,
        string? projectId,
        string? guildId,
        FeedHelpTask? task)
        => new(
            IsMember: (projectId is not null && viewer.MemberProjects.Contains(projectId))
                || (guildId is not null && viewer.MemberGuilds.Contains(guildId)),
            IsFollowing: (projectId is not null && viewer.FollowedProjects.Contains(projectId))
                || (guildId is not null && viewer.FollowedGuilds.Contains(guildId)),
            CanClaim: task is not null
                && !string.Equals(authorId, viewer.UserId, StringComparison.Ordinal)
                && TaskClaimRule.CanClaimInPlace(task.ClaimFacts, viewerIsProjectMember: viewer.MemberProjects.Contains(task.ProjectId)));

    /// <summary>The funding mark from an envelope's {"percent":N} metadata - the only figure a funding card carries.</summary>
    private static FeedFundingDto? FundingOf(string? metadata)
    {
        if (string.IsNullOrWhiteSpace(metadata))
            return null;
        try
        {
            using var document = JsonDocument.Parse(metadata);
            return document.RootElement.TryGetProperty("percent", out var percent) && percent.TryGetInt32(out var value)
                ? new FeedFundingDto(value)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static FeedThreadDto? ThreadOf(string? metadata)
    {
        if (string.IsNullOrWhiteSpace(metadata))
            return null;
        try
        {
            using var document = JsonDocument.Parse(metadata);
            if (!document.RootElement.TryGetProperty("thread", out var thread))
                return null;
            string? Text(string name) => thread.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
            return Text("source") is { } source && Text("commentId") is { } commentId
                ? new FeedThreadDto(source, commentId, Text("targetType"), Text("targetId"), Text("opportunityId"))
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IEnumerable<string?> IdsAbout(IEnumerable<FeedReason> reasons, FeedReasonSubject subject)
        => reasons.Where(reason => reason.About == subject).Select(reason => reason.AboutId);

    /// <summary>One page rule per scope kind, read by both paging modes (Feed/AGENTS.md §Paging, Q1).</summary>
    private static FeedPagePolicy PolicyFor(FeedScope scope, int limit) => scope.Kind switch
    {
        FeedScopeKind.Home => new FeedPagePolicy(
            limit, SubjectCap: FeedRanking.HomeSubjectCap, AuthorCap: FeedRanking.HomeAuthorCap, DiscoveryEvery: FeedRanking.DiscoveryEvery, RelaxCapsWhenShort: false),
        // One subject read newest first: any cap would thin a one-writer project and reorder it.
        FeedScopeKind.Project or FeedScopeKind.Guild => new FeedPagePolicy(
            limit, SubjectCap: null, AuthorCap: null, DiscoveryEvery: null, RelaxCapsWhenShort: false),
        // A tag cuts across subjects: only the per-author cap, so one prolific writer cannot own the tag.
        FeedScopeKind.Tag => new FeedPagePolicy(
            limit, SubjectCap: null, AuthorCap: FeedRanking.HomeAuthorCap, DiscoveryEvery: null, RelaxCapsWhenShort: false),
        _ => throw new ArgumentOutOfRangeException(nameof(scope), scope.Kind, "Unknown feed scope kind"),
    };

    /// <summary>Why a card is in a scoped feed when nothing more specific applies: its subject, its tag, or its sector.</summary>
    private static FeedReason? ScopeReasonFor(PageContext context, CandidateRow row) => context.Scope.Kind switch
    {
        FeedScopeKind.Project => new(FeedReasonKind.InScope, FeedReasonSubject.Project, context.Scope.Id),
        FeedScopeKind.Guild => new(FeedReasonKind.InScope, FeedReasonSubject.Guild, context.Scope.Id),
        FeedScopeKind.Tag when context.TagSector is { } sector && !row.Hashtags.Contains(context.Scope.Id!)
            => new(FeedReasonKind.InScope, FeedReasonSubject.Sector, sector),
        FeedScopeKind.Tag => new(FeedReasonKind.InScope, FeedReasonSubject.Tag, context.Scope.Id),
        _ => null,
    };

    /// <summary>The viewer's follows plus their interests in topic space: engaged tags, project sectors, skills.</summary>
    private static FeedViewer ViewerFrom(string viewerId, FeedViewerFacts facts, FeedTopicCanon canon)
    {
        var interests = new HashSet<FeedTopic>();
        foreach (var tag in facts.EngagedHashtags)
            interests.UnionWith(canon.TopicsOf(tag));
        foreach (var sector in facts.ProjectSectors)
            interests.Add(FeedTopic.Sector(sector));
        foreach (var skill in facts.SkillNames)
            interests.UnionWith(canon.TopicsOfName(skill));

        return new FeedViewer(
            viewerId,
            facts.FollowedProjects,
            facts.MemberProjects,
            facts.FollowedGuilds,
            facts.MemberGuilds,
            facts.FollowedPeople,
            interests);
    }

    /// <summary>Newest activity first: (COALESCE(lastActivityAt, createdAt) desc, id desc) - a row the projector has not touched sorts by createdAt as before.</summary>
    private static IQueryable<Post> Newest(IQueryable<Post> posts)
        => posts.OrderByDescending(post => FeedSql.EffectiveAt(post.lastActivityAt, post.createdAt)).ThenByDescending(post => post.id);

    /// <summary>Strictly after <paramref name="key"/> in (effective time desc, id desc) order; null = everything.</summary>
    private static IQueryable<Post> Below(IQueryable<Post> posts, FeedKey? key)
    {
        if (key is null)
            return posts;
        var at = key.CreatedAt;
        var id = key.Id;
        return posts.Where(post => FeedSql.EffectiveAt(post.lastActivityAt, post.createdAt) < at
            || (FeedSql.EffectiveAt(post.lastActivityAt, post.createdAt) == at && string.Compare(post.id, id) < 0));
    }

    private static IQueryable<Post> AtOrAbove(IQueryable<Post> posts, FeedKey key)
    {
        var at = key.CreatedAt;
        var id = key.Id;
        return posts.Where(post => FeedSql.EffectiveAt(post.lastActivityAt, post.createdAt) > at
            || (FeedSql.EffectiveAt(post.lastActivityAt, post.createdAt) == at && string.Compare(post.id, id) >= 0));
    }

    private static readonly Expression<Func<Post, CandidateRow>> ToRow = post => new CandidateRow
    {
        Id = post.id,
        AuthorId = post.authorId,
        ProjectId = post.projectId,
        GuildId = post.guildId,
        OpportunityId = post.opportunityId,
        EventId = post.eventId,
        CreatedAt = post.createdAt,
        LastActivityAt = post.lastActivityAt,
        ActivityState = post.activityState,
        Quality = post.trendingScore,
        Hashtags = post.hashtags,
        ProjectPublishedAt = post.Project != null ? post.Project.publishedAt : null,
        ProjectCategories = post.Project != null ? post.Project.categories : null,
    };

    private sealed record PageContext(
        FeedScope Scope,
        string? ViewerId,
        FeedViewer Viewer,
        FeedTopicCanon Canon,
        DateTime AsOf,
        IQueryable<Post> Candidates)
    {
        /// <summary>The same candidates before the asOf bound (new-since reads past it).</summary>
        public IQueryable<Post> Readable { get; init; } = Candidates;

        /// <summary>The scope key plus the view/kinds filter, which is what a cursor is bound to.</summary>
        public string CursorKey { get; init; } = Scope.Key;

        public IReadOnlyDictionary<string, string> SectorLabels { get; init; } = new Dictionary<string, string>();

        /// <summary>The sector a tag scope's tag names (via TaxonomyTerm), if it names one.</summary>
        public string? TagSector { get; init; }
    }

    /// <summary>The cursor's window state, mutable for the length of one request.</summary>
    private sealed class Window
    {
        public Window(FeedCursor? cursor)
        {
            Top = cursor?.Top;
            Floor = cursor?.Floor;
            Served = new HashSet<ulong>(cursor?.Served ?? new HashSet<ulong>());
            Exhausted = cursor?.Exhausted ?? false;
        }

        public FeedKey? Top { get; set; }
        public FeedKey? Floor { get; set; }
        public HashSet<ulong> Served { get; }
        public bool Exhausted { get; set; }
    }

    private sealed class CandidateRow
    {
        private ulong? _fingerprint;

        public string Id { get; init; } = string.Empty;
        public string AuthorId { get; init; } = string.Empty;
        public string? ProjectId { get; init; }
        public string? GuildId { get; init; }
        public string? OpportunityId { get; init; }
        public string? EventId { get; init; }
        public DateTime CreatedAt { get; init; }
        public DateTime? LastActivityAt { get; init; }
        public string? ActivityState { get; init; }

        /// <summary>Significant transitions inside the boost window; filled after the read (AttachTransitionsAsync).</summary>
        public int RecentTransitions { get; set; }

        public decimal Quality { get; init; }
        public string[] Hashtags { get; init; } = [];
        public DateTime? ProjectPublishedAt { get; init; }
        public string? ProjectCategories { get; init; }

        public ulong Fingerprint => _fingerprint ??= FeedCursor.Fingerprint(Id);

        /// <summary>As UTC: Npgsql's legacy mode reads 'timestamp without time zone' as Unspecified; stored values are UTC.</summary>
        public FeedKey Key => new(DateTime.SpecifyKind(LastActivityAt ?? CreatedAt, DateTimeKind.Utc), Id);

        public FeedCandidate ToCandidate() => new(
            Id,
            AuthorId,
            ProjectId,
            GuildId,
            OpportunityId,
            EventId,
            CreatedAt,
            (double)Quality,
            ProjectPublishedAt,
            SplitCategories(ProjectCategories),
            Hashtags,
            LastActivityAt,
            ActivityState,
            RecentTransitions);
    }

    private sealed class HydrationRow
    {
        public string Id { get; init; } = string.Empty;
        public PostType Type { get; init; }
        public FeedSourceType? SourceType { get; init; }
        public string? SourceId { get; init; }
        public string AuthorId { get; init; } = string.Empty;
        public string? ProjectId { get; init; }
        public string? GuildId { get; init; }
        public string? OpportunityId { get; init; }
        public string? EventId { get; init; }
        public PostVisibility Visibility { get; init; }
        public string? Title { get; init; }
        public string Content { get; init; } = string.Empty;
        public string? Metadata { get; init; }
        public string[] Hashtags { get; init; } = [];
        public int Likes { get; init; }
        public int Comments { get; init; }
        public int Shares { get; init; }
        public DateTime CreatedAt { get; init; }

        /// <summary>The task a HELP_WANTED post asks for; NULL once that task is deleted (FK ON DELETE SET NULL).</summary>
        public string? TaskId { get; init; }

        public FeedSubjectKind? SubjectKind { get; init; }
        public string? SubjectId { get; init; }
        public DateTime? LastActivityAt { get; init; }
        public string? ActivityState { get; init; }
        public int ActivityCount { get; init; }
        public string? Snapshot { get; init; }

        public FeedSourceKey? SourceKey => SourceType is { } kind && SourceId is { } id ? new FeedSourceKey(kind, id) : null;
    }

    /// <summary>Project.categories is comma-separated sector codes (see ProjectQueryFilters.HasCategory).</summary>
    private static IReadOnlyList<string> SplitCategories(string? categories)
        => string.IsNullOrWhiteSpace(categories)
            ? []
            : categories.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(code => code.ToUpperInvariant())
                .Distinct(StringComparer.Ordinal)
                .ToList();
}
