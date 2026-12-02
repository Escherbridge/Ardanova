namespace ArdaNova.Infrastructure.Feed;

using ArdaNova.Application.DTOs;
using ArdaNova.Application.Feed;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

/// <inheritdoc/>
/// <remarks>Data access only, AsNoTracking throughout; every visibility decision stays in FeedService.</remarks>
public sealed class FeedReadStore : IFeedReadStore
{
    /// <summary>How many of the viewer's most recent engaged posts their interest tags are read from.</summary>
    public const int EngagedPostWindow = 200;

    private readonly ArdaNovaDbContext _context;

    public FeedReadStore(ArdaNovaDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public async Task<FeedViewerFacts> ReadViewerAsync(string viewerId, CancellationToken ct = default)
    {
        var followedProjects = await _context.ProjectFollows.AsNoTracking()
            .Where(follow => follow.userId == viewerId).Select(follow => follow.projectId).ToListAsync(ct);
        var memberProjects = await _context.ProjectMembers.AsNoTracking()
            .Where(member => member.userId == viewerId).Select(member => member.projectId)
            .Union(_context.Projects.Where(project => project.createdById == viewerId).Select(project => project.id))
            .ToListAsync(ct);
        var followedGuilds = await _context.GuildFollows.AsNoTracking()
            .Where(follow => follow.userId == viewerId).Select(follow => follow.guildId).ToListAsync(ct);
        var memberGuilds = await _context.GuildMembers.AsNoTracking()
            .Where(member => member.userId == viewerId).Select(member => member.guildId)
            .Union(_context.Guilds.Where(guild => guild.ownerId == viewerId).Select(guild => guild.id))
            .ToListAsync(ct);
        var followedPeople = await _context.UserFollows.AsNoTracking()
            .Where(follow => follow.followerId == viewerId).Select(follow => follow.followingId).ToListAsync(ct);

        var ownProjects = followedProjects.Concat(memberProjects).Distinct().ToArray();
        var categories = await _context.Projects.AsNoTracking()
            .Where(project => ownProjects.Contains(project.id))
            .Select(project => project.categories)
            .ToListAsync(ct);

        // Three index range reads - Post(authorId, createdAt), PostLike(userId, createdAt), PostComment(authorId,
        // createdAt) - each the viewer's latest 200, newest first, so the cost is O(200) whatever their history.
        // No hashtag filter here on purpose: joining Post to filter would make Postgres fetch and sort every like or
        // reply before the LIMIT. Untagged posts are read below and simply contribute no tags.
        var authored = await _context.Posts.AsNoTracking()
            .Where(post => post.authorId == viewerId)
            .OrderByDescending(post => post.createdAt)
            .Take(EngagedPostWindow)
            .Select(post => new Engagement(post.id, post.createdAt))
            .ToListAsync(ct);
        var liked = await _context.PostLikes.AsNoTracking()
            .Where(like => like.userId == viewerId)
            .OrderByDescending(like => like.createdAt)
            .Take(EngagedPostWindow)
            .Select(like => new Engagement(like.postId, like.createdAt))
            .ToListAsync(ct);
        var replied = await _context.PostComments.AsNoTracking()
            .Where(reply => reply.authorId == viewerId)
            .OrderByDescending(reply => reply.createdAt)
            .Take(EngagedPostWindow)
            .Select(reply => new Engagement(reply.postId, reply.createdAt))
            .ToListAsync(ct);
        var engagedIds = authored.Concat(liked).Concat(replied)
            .GroupBy(engagement => engagement.PostId, StringComparer.Ordinal)
            .OrderByDescending(group => group.Max(engagement => engagement.At))
            .Take(EngagedPostWindow)
            .Select(group => group.Key)
            .ToArray();
        var engaged = engagedIds.Length == 0 ? [] : await _context.Posts.AsNoTracking()
            .Where(post => engagedIds.Contains(post.id) && post.hashtags.Length > 0)
            .Select(post => post.hashtags)
            .ToListAsync(ct);

        var skills = await _context.UserSkills.AsNoTracking()
            .Where(skill => skill.userId == viewerId).Select(skill => skill.skill).ToListAsync(ct);

        return new FeedViewerFacts(
            followedProjects.ToHashSet(StringComparer.Ordinal),
            memberProjects.ToHashSet(StringComparer.Ordinal),
            followedGuilds.ToHashSet(StringComparer.Ordinal),
            memberGuilds.ToHashSet(StringComparer.Ordinal),
            followedPeople.ToHashSet(StringComparer.Ordinal),
            categories.SelectMany(SplitCategories).Distinct(StringComparer.Ordinal).ToList(),
            engaged.SelectMany(tags => tags).Distinct(StringComparer.Ordinal).ToList(),
            skills);
    }

    /// <inheritdoc/>
    public FeedViewerObjects ObjectsOf(string viewerId)
    {
        var assigned = _context.ProjectTasks.AsNoTracking().Where(task => task.assignedToId == viewerId);
        return new FeedViewerObjects(
            MemberProjectIds: _context.ProjectMembers.AsNoTracking().Where(member => member.userId == viewerId).Select(member => member.projectId)
                .Union(_context.Projects.AsNoTracking().Where(project => project.createdById == viewerId).Select(project => project.id)),
            MemberGuildIds: _context.GuildMembers.AsNoTracking().Where(member => member.userId == viewerId).Select(member => member.guildId)
                .Union(_context.Guilds.AsNoTracking().Where(guild => guild.ownerId == viewerId).Select(guild => guild.id)),
            OwnedProjectIds: _context.Projects.AsNoTracking().Where(project => project.createdById == viewerId).Select(project => project.id),
            OwnedGuildIds: _context.Guilds.AsNoTracking().Where(guild => guild.ownerId == viewerId).Select(guild => guild.id),
            OwnedOpportunityIds: _context.Opportunities.AsNoTracking().Where(opportunity => opportunity.posterId == viewerId).Select(opportunity => opportunity.id),
            OwnedEventIds: _context.Events.AsNoTracking().Where(evt => evt.organizerId == viewerId).Select(evt => evt.id),
            AssignedTaskIds: assigned.Select(task => task.id),
            ActionableTaskIds: assigned.Where(task => task.status != Domain.Models.Enums.TaskStatus.COMPLETED).Select(task => task.id));
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, FeedDetailDto>> ReadDetailsAsync(
        IReadOnlyCollection<FeedDetailRequest> requests,
        CancellationToken ct = default)
    {
        var details = new Dictionary<string, FeedDetailDto>(StringComparer.Ordinal);
        string[] IdsOf(FeedSubjectKind kind) => requests.Where(request => request.Kind == kind).Select(request => request.ObjectId).Distinct().ToArray();
        IEnumerable<string> PostsOf(FeedSubjectKind kind, string id) => requests.Where(request => request.Kind == kind && request.ObjectId == id).Select(request => request.PostId);

        var products = IdsOf(FeedSubjectKind.PRODUCT);
        if (products.Length > 0)
        {
            foreach (var product in await _context.Products.AsNoTracking().Where(row => products.Contains(row.id)).Select(row => new { row.id, row.price, row.category }).ToListAsync(ct))
                foreach (var post in PostsOf(FeedSubjectKind.PRODUCT, product.id))
                    details[post] = new FeedDetailDto(Product: new FeedProductDetailDto(PriceLabel(product.price), product.category));
        }

        var proposals = IdsOf(FeedSubjectKind.PROPOSAL);
        if (proposals.Length > 0)
        {
            foreach (var proposal in await _context.Proposals.AsNoTracking().Where(row => proposals.Contains(row.id)).Select(row => new { row.id, row.votingEnd, row.status }).ToListAsync(ct))
                foreach (var post in PostsOf(FeedSubjectKind.PROPOSAL, proposal.id))
                    details[post] = new FeedDetailDto(Proposal: new FeedProposalDetailDto(
                        proposal.votingEnd is { } end ? DateTime.SpecifyKind(end, DateTimeKind.Utc) : null,
                        proposal.status is ProposalStatus.PASSED or ProposalStatus.REJECTED or ProposalStatus.EXECUTED or ProposalStatus.EXPIRED
                            ? proposal.status.ToString()
                            : null));
        }

        var opportunities = IdsOf(FeedSubjectKind.OPPORTUNITY);
        if (opportunities.Length > 0)
        {
            foreach (var opportunity in await _context.Opportunities.AsNoTracking().Where(row => opportunities.Contains(row.id)).Select(row => new { row.id, row.projectRole, row.requirements, row.status }).ToListAsync(ct))
                foreach (var post in PostsOf(FeedSubjectKind.OPPORTUNITY, opportunity.id))
                    details[post] = new FeedDetailDto(Opportunity: new FeedOpportunityDetailDto(
                        opportunity.projectRole?.ToString(), FirstLine(opportunity.requirements, 120), opportunity.status.ToString()));
        }

        var events = IdsOf(FeedSubjectKind.EVENT);
        if (events.Length > 0)
        {
            foreach (var evt in await _context.Events.AsNoTracking().Where(row => events.Contains(row.id)).Select(row => new { row.id, row.startDate, row.endDate, row.location, row.isOnline }).ToListAsync(ct))
                foreach (var post in PostsOf(FeedSubjectKind.EVENT, evt.id))
                    details[post] = new FeedDetailDto(Event: new FeedEventDetailDto(
                        DateTime.SpecifyKind(evt.startDate, DateTimeKind.Utc), DateTime.SpecifyKind(evt.endDate, DateTimeKind.Utc),
                        evt.isOnline ? null : evt.location));
        }

        var projects = IdsOf(FeedSubjectKind.PROJECT);
        if (projects.Length > 0)
        {
            foreach (var project in await _context.Projects.AsNoTracking().Where(row => projects.Contains(row.id)).Select(row => new { row.id, row.problemStatement, row.status }).ToListAsync(ct))
                foreach (var post in PostsOf(FeedSubjectKind.PROJECT, project.id))
                    details[post] = new FeedDetailDto(Project: new FeedProjectDetailDto(Cut(project.problemStatement, 200), project.status.ToString()));
        }

        var guilds = IdsOf(FeedSubjectKind.GUILD);
        if (guilds.Length > 0)
        {
            // Guild pages are public (GuildsController reads carry no authorization); counts are the page's own stored columns.
            foreach (var guild in await _context.Guilds.AsNoTracking().Where(row => guilds.Contains(row.id)).Select(row => new { row.id, row.description, row.membersCount, row.projectsCount }).ToListAsync(ct))
                foreach (var post in PostsOf(FeedSubjectKind.GUILD, guild.id))
                    details[post] = new FeedDetailDto(Guild: new FeedGuildDetailDto(FirstLine(guild.description, 140), Math.Max(0, guild.membersCount), Math.Max(0, guild.projectsCount)));
        }

        return details;
    }

    /// <summary>"$120" or "$12.50": the shop lists no currency column, so the card shows the listed number with a dollar sign.</summary>
    private static string PriceLabel(decimal price)
        => "$" + (price % 1 == 0 ? price.ToString("0", System.Globalization.CultureInfo.InvariantCulture) : price.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));

    private static string? FirstLine(string? text, int length)
        => text?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() is { Length: > 0 } line ? Cut(line, length) : null;

    private static string Cut(string text, int length)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= length ? trimmed : trimmed[..(length - 1)].TrimEnd() + "\u2026";
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, FeedTagDto>> ReadTagsAsync(IReadOnlyCollection<string> slugs, CancellationToken ct = default)
    {
        var wanted = slugs.Distinct(StringComparer.Ordinal).ToArray();
        if (wanted.Length == 0)
            return new Dictionary<string, FeedTagDto>(StringComparer.Ordinal);

        return await _context.Tags.AsNoTracking()
            .Where(tag => tag.isActive && wanted.Contains(tag.slug))
            .Select(tag => new FeedTagDto(tag.slug, tag.label, tag.kind))
            .ToDictionaryAsync(tag => tag.Slug, StringComparer.Ordinal, ct);
    }

    /// <inheritdoc/>
    public IQueryable<string> TaskIdsOnProjects(IQueryable<string> projectIds)
        => _context.ProjectTasks.AsNoTracking().Where(task => projectIds.Contains(task.projectId)).Select(task => task.id);

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, FeedPostActivity>> ReadActivityAsync(
        IReadOnlyCollection<string> postIds,
        CancellationToken ct = default)
    {
        var ids = postIds.ToArray();
        if (ids.Length == 0)
            return new Dictionary<string, FeedPostActivity>(StringComparer.Ordinal);

        // Per post: the newest three rows, and the newest state transition (which may be older than those three).
        var latest = await _context.Posts.AsNoTracking()
            .Where(post => ids.Contains(post.id))
            .Select(post => new
            {
                post.id,
                Rows = _context.FeedActivities
                    .Where(activity => activity.postId == post.id && !FeedActivityRules.Hidden.Contains(activity.kind))
                    .OrderByDescending(activity => activity.occurredAt).ThenByDescending(activity => activity.id)
                    .Take(3)
                    .Select(activity => new ActivityShape
                    {
                        Kind = activity.kind,
                        State = activity.state,
                        ActorId = activity.actorId,
                        ActorName = activity.Actor != null ? activity.Actor.name : null,
                        OccurredAt = activity.occurredAt,
                        Text = activity.text,
                    })
                    .ToList(),
            })
            .ToListAsync(ct);
        var transitions = await _context.Posts.AsNoTracking()
            .Where(post => ids.Contains(post.id))
            .Select(post => new
            {
                post.id,
                Row = _context.FeedActivities
                    .Where(activity => activity.postId == post.id)
                    .Where(FeedActivityRules.IsTransition)
                    .OrderByDescending(activity => activity.occurredAt).ThenByDescending(activity => activity.id)
                    .Select(activity => new ActivityShape
                    {
                        Kind = activity.kind,
                        State = activity.state,
                        ActorId = activity.actorId,
                        ActorName = activity.Actor != null ? activity.Actor.name : null,
                        OccurredAt = activity.occurredAt,
                        Text = activity.text,
                    })
                    .FirstOrDefault(),
            })
            .ToListAsync(ct);

        var helpRequests = await _context.Posts.AsNoTracking()
            .Where(post => ids.Contains(post.id))
            .Select(post => new
            {
                post.id,
                Row = _context.FeedActivities
                    .Where(activity => activity.postId == post.id
                        && (activity.kind == FeedActivityKinds.HelpRequested || activity.kind == FeedActivityKinds.HelpWithdrawn))
                    .OrderByDescending(activity => activity.occurredAt).ThenByDescending(activity => activity.id)
                    .Select(activity => new ActivityShape
                    {
                        Kind = activity.kind,
                        State = activity.state,
                        ActorId = activity.actorId,
                        ActorName = activity.Actor != null ? activity.Actor.name : null,
                        OccurredAt = activity.occurredAt,
                        Text = activity.text,
                    })
                    .FirstOrDefault(),
            })
            .ToListAsync(ct);

        var counts = await _context.FeedActivities.AsNoTracking()
            .Where(activity => ids.Contains(activity.postId) && !FeedActivityRules.Hidden.Contains(activity.kind))
            .GroupBy(activity => activity.postId)
            .Select(group => new { PostId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.PostId, row => row.Count, StringComparer.Ordinal, ct);

        var transitionById = transitions.ToDictionary(row => row.id, row => row.Row, StringComparer.Ordinal);
        var helpById = helpRequests.ToDictionary(row => row.id, row => row.Row, StringComparer.Ordinal);
        return latest.ToDictionary(
            row => row.id,
            row => new FeedPostActivity(
                row.Rows.Select(shape => shape.ToRow()).ToList(),
                transitionById.GetValueOrDefault(row.id)?.ToRow(),
                helpById.GetValueOrDefault(row.id) is { Kind: FeedActivityKinds.HelpRequested } ask ? ask.ToRow() : null,
                counts.GetValueOrDefault(row.id)),
            StringComparer.Ordinal);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, int>> ReadTransitionCountsAsync(
        IReadOnlyCollection<string> postIds,
        DateTime from,
        DateTime to,
        CancellationToken ct = default)
    {
        var ids = postIds.ToArray();
        if (ids.Length == 0)
            return new Dictionary<string, int>(StringComparer.Ordinal);

        return await _context.FeedActivities.AsNoTracking()
            .Where(activity => ids.Contains(activity.postId) && activity.occurredAt > from && activity.occurredAt <= to)
            .Where(FeedActivityRules.IsTransition)
            .GroupBy(activity => activity.postId)
            .Select(group => new { PostId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.PostId, row => row.Count, StringComparer.Ordinal, ct);
    }

    /// <inheritdoc/>
    public IQueryable<string> RaisedPostIds(DateTime from, DateTime to)
        => _context.FeedActivities.AsNoTracking()
            .Where(activity => activity.occurredAt > from && activity.occurredAt <= to)
            .Where(FeedActivityRules.IsTransition)
            .Select(activity => activity.postId);

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<(FeedSubjectKind Kind, string Id), string>> ReadSubjectProjectsAsync(
        IReadOnlyCollection<(FeedSubjectKind Kind, string Id)> subjects,
        CancellationToken ct = default)
    {
        var projects = subjects.Where(subject => subject.Kind == FeedSubjectKind.PROJECT).Select(subject => subject.Id).Distinct().ToArray();
        var tasks = subjects.Where(subject => subject.Kind == FeedSubjectKind.TASK).Select(subject => subject.Id).Distinct().ToArray();
        var found = new Dictionary<(FeedSubjectKind Kind, string Id), string>();
        foreach (var id in projects)
            found[(FeedSubjectKind.PROJECT, id)] = id;
        async Task AddAsync<TRow>(FeedSubjectKind kind, IQueryable<TRow> query, Func<TRow, string> idOf, Func<TRow, string?> projectOf)
        {
            foreach (var row in await query.ToListAsync(ct))
                found[(kind, idOf(row))] = projectOf(row) ?? string.Empty;
        }

        var opportunities = subjects.Where(subject => subject.Kind == FeedSubjectKind.OPPORTUNITY).Select(subject => subject.Id).Distinct().ToArray();
        if (opportunities.Length > 0)
            await AddAsync(FeedSubjectKind.OPPORTUNITY, _context.Opportunities.AsNoTracking().Where(row => opportunities.Contains(row.id)).Select(row => new { row.id, row.projectId }), row => row.id, row => row.projectId);
        var events = subjects.Where(subject => subject.Kind == FeedSubjectKind.EVENT).Select(subject => subject.Id).Distinct().ToArray();
        if (events.Length > 0)
            await AddAsync(FeedSubjectKind.EVENT, _context.Events.AsNoTracking().Where(row => events.Contains(row.id)).Select(row => new { row.id, row.projectId }), row => row.id, row => row.projectId);
        var proposals = subjects.Where(subject => subject.Kind == FeedSubjectKind.PROPOSAL).Select(subject => subject.Id).Distinct().ToArray();
        if (proposals.Length > 0)
            await AddAsync(FeedSubjectKind.PROPOSAL, _context.Proposals.AsNoTracking().Where(row => proposals.Contains(row.id)).Select(row => new { row.id, row.projectId }), row => row.id, row => row.projectId);
        var products = subjects.Where(subject => subject.Kind == FeedSubjectKind.PRODUCT).Select(subject => subject.Id).Distinct().ToArray();
        if (products.Length > 0)
            await AddAsync(FeedSubjectKind.PRODUCT, _context.Products.AsNoTracking().Where(row => products.Contains(row.id)).Select(row => new { row.id, row.projectId }), row => row.id, row => row.projectId);

        if (tasks.Length > 0)
        {
            foreach (var task in await _context.ProjectTasks.AsNoTracking()
                         .Where(task => tasks.Contains(task.id))
                         .Select(task => new { task.id, task.projectId })
                         .ToListAsync(ct))
                found[(FeedSubjectKind.TASK, task.id)] = task.projectId;
        }

        return found;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlySet<(FeedSubjectKind Kind, string Id)>> ReadExistingSubjectsAsync(
        IReadOnlyCollection<(FeedSubjectKind Kind, string Id)> subjects,
        CancellationToken ct = default)
    {
        var existing = new HashSet<(FeedSubjectKind Kind, string Id)>();
        string[] IdsOf(FeedSubjectKind kind) => subjects.Where(subject => subject.Kind == kind).Select(subject => subject.Id).Distinct().ToArray();
        async Task AddAsync(FeedSubjectKind kind, IQueryable<string> query)
        {
            foreach (var id in await query.ToListAsync(ct))
                existing.Add((kind, id));
        }

        var projects = IdsOf(FeedSubjectKind.PROJECT);
        if (projects.Length > 0)
            await AddAsync(FeedSubjectKind.PROJECT, _context.Projects.AsNoTracking().Where(row => projects.Contains(row.id)).Select(row => row.id));
        var tasks = IdsOf(FeedSubjectKind.TASK);
        if (tasks.Length > 0)
            await AddAsync(FeedSubjectKind.TASK, _context.ProjectTasks.AsNoTracking().Where(row => tasks.Contains(row.id)).Select(row => row.id));
        var opportunities = IdsOf(FeedSubjectKind.OPPORTUNITY);
        if (opportunities.Length > 0)
            await AddAsync(FeedSubjectKind.OPPORTUNITY, _context.Opportunities.AsNoTracking().Where(row => opportunities.Contains(row.id)).Select(row => row.id));
        var events = IdsOf(FeedSubjectKind.EVENT);
        if (events.Length > 0)
            await AddAsync(FeedSubjectKind.EVENT, _context.Events.AsNoTracking().Where(row => events.Contains(row.id)).Select(row => row.id));
        var guilds = IdsOf(FeedSubjectKind.GUILD);
        if (guilds.Length > 0)
            await AddAsync(FeedSubjectKind.GUILD, _context.Guilds.AsNoTracking().Where(row => guilds.Contains(row.id)).Select(row => row.id));
        return existing;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<FeedTaxonomyTerm>> ReadTaxonomyAsync(CancellationToken ct = default)
        => await _context.TaxonomyTerms.AsNoTracking()
            .Where(term => term.isActive)
            .Select(term => new FeedTaxonomyTerm(term.kind, term.slug, term.label, term.Parent != null ? term.Parent.slug : null))
            .ToListAsync(ct);

    /// <inheritdoc/>
    public async Task<FeedNames> ReadNamesAsync(FeedNameRequest request, CancellationToken ct = default)
    {
        var projectIds = request.ProjectIds.ToArray();
        var guildIds = request.GuildIds.ToArray();
        var opportunityIds = request.OpportunityIds.ToArray();
        var eventIds = request.EventIds.ToArray();
        var personIds = request.PersonIds.ToArray();

        var projects = projectIds.Length == 0 ? [] : await _context.Projects.AsNoTracking()
            .Where(project => projectIds.Contains(project.id))
            .Select(project => new { project.id, project.title, project.slug, project.summary, project.categories })
            .ToListAsync(ct);
        var guilds = guildIds.Length == 0 ? [] : await _context.Guilds.AsNoTracking()
            .Where(guild => guildIds.Contains(guild.id))
            .Select(guild => new FeedGuildName(guild.id, guild.name, guild.slug))
            .ToListAsync(ct);
        var opportunities = opportunityIds.Length == 0 ? [] : await _context.Opportunities.AsNoTracking()
            .Where(opportunity => opportunityIds.Contains(opportunity.id))
            .Select(opportunity => new FeedOpportunityName(opportunity.id, opportunity.title, opportunity.slug))
            .ToListAsync(ct);
        var events = eventIds.Length == 0 ? [] : await _context.Events.AsNoTracking()
            .Where(evt => eventIds.Contains(evt.id))
            .Select(evt => new FeedEventName(evt.id, evt.title, evt.startDate))
            .ToListAsync(ct);
        var people = personIds.Length == 0 ? [] : await _context.Users.AsNoTracking()
            .Where(user => personIds.Contains(user.id))
            .Select(user => new FeedPersonName(user.id, user.name, user.image))
            .ToListAsync(ct);

        return new FeedNames(
            projects.ToDictionary(
                project => project.id,
                project => new FeedProjectName(project.id, project.title, project.slug, project.summary, SplitCategories(project.categories)),
                StringComparer.Ordinal),
            guilds.ToDictionary(guild => guild.Id, StringComparer.Ordinal),
            opportunities.ToDictionary(opportunity => opportunity.Id, StringComparer.Ordinal),
            events.ToDictionary(evt => evt.Id, StringComparer.Ordinal),
            people.ToDictionary(person => person.Id, StringComparer.Ordinal));
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, FeedHelpTask>> ReadHelpTasksAsync(
        IReadOnlyCollection<string> taskIds,
        CancellationToken ct = default)
    {
        var ids = taskIds.ToArray();
        if (ids.Length == 0)
            return new Dictionary<string, FeedHelpTask>(StringComparer.Ordinal);

        // One read: the task row, its assignee's name and an EXISTS on TaskCommerceAgreement(taskId).
        var tasks = await _context.ProjectTasks.AsNoTracking()
            .Where(task => ids.Contains(task.id))
            .Select(task => new FeedHelpTask(
                task.id,
                task.projectId,
                task.assignedToId,
                task.AssignedTo != null ? task.AssignedTo.name : null,
                task.status,
                task.escrowStatus,
                _context.TaskCommerceAgreements.Any(agreement => agreement.taskId == task.id),
                task.equityReward))
            .ToListAsync(ct);
        return tasks.ToDictionary(task => task.Id, StringComparer.Ordinal);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, int>> ReadThreadReplyCountsAsync(
        FeedSourceType kind,
        IReadOnlyCollection<string> rootCommentIds,
        CancellationToken ct = default)
    {
        var roots = rootCommentIds.ToArray();
        if (roots.Length == 0)
            return new Dictionary<string, int>();

        var counts = kind switch
        {
            FeedSourceType.PROJECT_COMMENT => await _context.ProjectComments.AsNoTracking()
                .Where(reply => reply.parentId != null && roots.Contains(reply.parentId))
                .GroupBy(reply => reply.parentId!)
                .Select(group => new { Root = group.Key, Count = group.Count() })
                .ToListAsync(ct),
            FeedSourceType.OPPORTUNITY_COMMENT => await _context.OpportunityComments.AsNoTracking()
                .Where(reply => reply.parentId != null && roots.Contains(reply.parentId))
                .GroupBy(reply => reply.parentId!)
                .Select(group => new { Root = group.Key, Count = group.Count() })
                .ToListAsync(ct),
            _ => [],
        };
        return counts.ToDictionary(row => row.Root, row => row.Count, StringComparer.Ordinal);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<string>> ReadScorablePostIdsAsync(CancellationToken ct = default)
        => await _context.Posts.AsNoTracking()
            .Where(post => post.retractedAt == null)
            .OrderBy(post => post.id)
            .Select(post => post.id)
            .ToListAsync(ct);

    /// <inheritdoc/>
    public async Task<IReadOnlyList<FeedQualityRow>> ReadQualitySignalsAsync(
        IReadOnlyCollection<string> postIds,
        CancellationToken ct = default)
    {
        var ids = postIds.ToArray();
        if (ids.Length == 0)
            return [];

        var posts = await _context.Posts.AsNoTracking()
            .Where(post => ids.Contains(post.id))
            .Select(post => new { post.id, post.authorId, post.type, post.sourceType, post.sourceId, post.trendingScore })
            .ToListAsync(ct);

        // Distinct accounts other than the post's author, counted from the rows: a self-like, a repeated share or a
        // counter that drifted cannot move the score (Feed/AGENTS.md §Quality score).
        var likers = await CountOthersAsync(_context.PostLikes.AsNoTracking()
            .Where(like => ids.Contains(like.postId) && like.userId != like.Post!.authorId)
            .Select(like => new Engager { PostId = like.postId, UserId = like.userId }), ct);
        var sharers = await CountOthersAsync(_context.PostShares.AsNoTracking()
            .Where(share => ids.Contains(share.postId) && share.userId != share.Post!.authorId)
            .Select(share => new Engager { PostId = share.postId, UserId = share.userId }), ct);
        var bookmarkers = await CountOthersAsync(_context.PostBookmarks.AsNoTracking()
            .Where(bookmark => ids.Contains(bookmark.postId) && bookmark.userId != bookmark.Post!.authorId)
            .Select(bookmark => new Engager { PostId = bookmark.postId, UserId = bookmark.userId }), ct);

        // Repliers: on the card, plus a DISCUSSION card's native thread; one person counts once across both.
        var repliers = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        void AddReplier(string postId, string userId) =>
            (repliers.TryGetValue(postId, out var people) ? people : repliers[postId] = new HashSet<string>(StringComparer.Ordinal))
                .Add(userId);

        foreach (var reply in await _context.PostComments.AsNoTracking()
                     .Where(reply => ids.Contains(reply.postId) && reply.authorId != reply.Post!.authorId)
                     .Select(reply => new { reply.postId, reply.authorId })
                     .Distinct()
                     .ToListAsync(ct))
            AddReplier(reply.postId, reply.authorId);

        foreach (var kind in new[] { FeedSourceType.PROJECT_COMMENT, FeedSourceType.OPPORTUNITY_COMMENT })
        {
            var cardsByRoot = posts
                .Where(post => post.type == PostType.DISCUSSION && post.sourceType == kind && post.sourceId != null)
                .ToDictionary(post => post.sourceId!, StringComparer.Ordinal);
            foreach (var (root, userId) in await ReadThreadRepliersAsync(kind, cardsByRoot.Keys.ToArray(), ct))
            {
                var card = cardsByRoot[root];
                if (userId != card.authorId)
                    AddReplier(card.id, userId);
            }
        }

        return posts
            .Select(post => new FeedQualityRow(
                post.id,
                post.trendingScore,
                new FeedQualitySignals(
                    likers.GetValueOrDefault(post.id),
                    repliers.TryGetValue(post.id, out var people) ? people.Count : 0,
                    sharers.GetValueOrDefault(post.id),
                    bookmarkers.GetValueOrDefault(post.id))))
            .ToList();
    }

    /// <summary>COUNT(DISTINCT userId) per post, in SQL.</summary>
    private static Task<Dictionary<string, int>> CountOthersAsync(IQueryable<Engager> engagers, CancellationToken ct)
        => engagers
            .GroupBy(engager => engager.PostId)
            .Select(group => new { PostId = group.Key, People = group.Select(engager => engager.UserId).Distinct().Count() })
            .ToDictionaryAsync(row => row.PostId, row => row.People, StringComparer.Ordinal, ct);

    /// <summary>Distinct (root comment, replier) pairs under the given native-thread roots.</summary>
    private async Task<List<(string Root, string UserId)>> ReadThreadRepliersAsync(
        FeedSourceType kind,
        string[] roots,
        CancellationToken ct)
    {
        if (roots.Length == 0)
            return [];

        var pairs = kind switch
        {
            FeedSourceType.PROJECT_COMMENT => await _context.ProjectComments.AsNoTracking()
                .Where(reply => reply.parentId != null && roots.Contains(reply.parentId))
                .Select(reply => new { Root = reply.parentId!, reply.userId })
                .Distinct()
                .ToListAsync(ct),
            FeedSourceType.OPPORTUNITY_COMMENT => await _context.OpportunityComments.AsNoTracking()
                .Where(reply => reply.parentId != null && roots.Contains(reply.parentId))
                .Select(reply => new { Root = reply.parentId!, reply.userId })
                .Distinct()
                .ToListAsync(ct),
            _ => [],
        };
        return pairs.Select(pair => (pair.Root, pair.userId)).ToList();
    }

    private sealed class ActivityShape
    {
        public string Kind { get; init; } = string.Empty;
        public string? State { get; init; }
        public string? ActorId { get; init; }
        public string? ActorName { get; init; }
        public DateTime OccurredAt { get; init; }
        public string? Text { get; init; }

        public FeedActivityRow ToRow() => new(Kind, State, ActorId, ActorName, DateTime.SpecifyKind(OccurredAt, DateTimeKind.Utc), Text);
    }

    /// <summary>One account's engagement with one post.</summary>
    private sealed class Engager
    {
        public string PostId { get; init; } = string.Empty;
        public string UserId { get; init; } = string.Empty;
    }

    /// <summary>When the viewer engaged with a post (wrote, liked or replied).</summary>
    private sealed record Engagement(string PostId, DateTime At);

    /// <summary>Project.categories is comma-separated sector codes.</summary>
    private static IReadOnlyList<string> SplitCategories(string? categories)
        => string.IsNullOrWhiteSpace(categories)
            ? []
            : categories.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(code => code.ToUpperInvariant())
                .ToList();
}
