namespace ArdaNova.Application.Feed;

using System.Linq.Expressions;
using System.Text.Json;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Domain.Policies;
using TaskStatus = ArdaNova.Domain.Models.Enums.TaskStatus;

/// <summary>The row an envelope was projected from: (sourceType, sourceId), unique on Post.</summary>
public readonly record struct FeedSourceKey(FeedSourceType SourceType, string SourceId);

/// <summary>The rows an envelope points at; the one that matches its source kind is its reason to exist.</summary>
public sealed record FeedEnvelopeTargets(
    string? ProjectId = null,
    string? GuildId = null,
    string? OpportunityId = null,
    string? EventId = null);

/// <summary>An envelope the rules want to exist, before it is a Post row.</summary>
/// <param name="Hashtags">Extracted from the source's copy (<see cref="FeedSource.Copy"/>); see Feed/AGENTS.md §Hashtags.</param>
/// <param name="Key">The (sourceType, sourceId) a card is unique on; null for the cards whose kind has no source type (MEMBER, PROPOSAL, PRODUCT).</param>
/// <param name="Subject">The object the card is about, its state and first activity; null for a NOTE card (an update or comment).</param>
public sealed record FeedEnvelope(
    PostType Type,
    FeedSourceKey? Key,
    PostVisibility Visibility,
    string AuthorId,
    DateTime OccurredAt,
    string? Title,
    string Content,
    string? Metadata,
    FeedEnvelopeTargets Targets,
    IReadOnlyList<string>? Hashtags = null,
    FeedCardSubject? Subject = null)
{
    /// <summary>One id per card the plan may insert: the source key, else the subject.</summary>
    public string Identity => Key is { } key ? $"{key.SourceType}:{key.SourceId}" : $"{Subject?.Ref}";
}

/// <summary>An envelope already stored, as far as the projector needs to judge it.</summary>
/// <param name="RetractedAt">Set while the source exists but no longer earns a card; see Feed/AGENTS.md §Retraction.</param>
/// <param name="Key">Null for a card with no source type (a subject-only kind, or one a person published).</param>
public sealed record StoredFeedEnvelope(
    string Id,
    FeedSourceKey? Key,
    PostVisibility Visibility,
    FeedEnvelopeTargets Targets,
    DateTime? RetractedAt = null,
    IReadOnlyList<string>? Hashtags = null,
    FeedSubjectKind? SubjectKind = null,
    string? SubjectId = null,
    string? ActivityState = null,
    string? Snapshot = null,
    DateTime CreatedAt = default);

/// <summary>A feedable source row, as the facts the rules read; one sealed record per FeedSourceType.</summary>
public abstract record FeedSource(string Id)
{
    public abstract FeedSourceType Kind { get; }

    /// <summary>All the source's own words (title, description, body) that hashtags are read from.</summary>
    public string? Copy { get; init; }

    /// <summary>The words a person wrote that the card shows as its main copy (updates, comments); null otherwise.</summary>
    public string? Body { get; init; }
}

/// <param name="AssignedGuildId">The guild the project was handed to; a published one becomes PROJECT_ADDED activity on that guild's card.</param>
public sealed record ProjectLaunchSource(
    string Id,
    string Title,
    string OwnerId,
    DateTime? PublishedAt,
    string? AssignedGuildId = null,
    DateTime UpdatedAt = default,
    int Members = 0,
    ProjectStatus Status = ProjectStatus.PUBLISHED)
    : FeedSource(Id)
{
    public override FeedSourceType Kind => FeedSourceType.PROJECT;
}

public sealed record ProjectUpdateSource(string Id, string ProjectId, string AuthorId, string Title, DateTime CreatedAt)
    : FeedSource(Id)
{
    public override FeedSourceType Kind => FeedSourceType.PROJECT_UPDATE;
}

/// <summary>A milestone; <paramref name="AssigneeId"/> is who the card credits when set.</summary>
public sealed record ProjectMilestoneSource(
    string Id, string ProjectId, string ProjectOwnerId, string Title, DateTime? CompletedAt, string? AssigneeId = null)
    : FeedSource(Id)
{
    public override FeedSourceType Kind => FeedSourceType.PROJECT_MILESTONE;
}

/// <summary>
/// A task; <paramref name="AssigneeId"/> is who the card credits when set. The help fields describe the one public
/// HELP_WANTED post on the task (Post.taskId is unique): it folds into the card as HELP_REQUESTED activity.
/// </summary>
public sealed record ProjectTaskSource(
    string Id,
    string ProjectId,
    string ProjectOwnerId,
    string Title,
    DateTime? CompletedAt,
    string? AssigneeId = null,
    TaskStatus Status = TaskStatus.TODO,
    DateTime CreatedAt = default,
    DateTime UpdatedAt = default,
    bool Paid = false,
    int? EstimatedHours = null,
    string? HelpPostId = null,
    string? HelpAuthorId = null,
    DateTime? HelpRequestedAt = null,
    bool ProjectPublished = true)
    : FeedSource(Id)
{
    public override FeedSourceType Kind => FeedSourceType.PROJECT_TASK;
}

/// <summary>A project's funding gate; Goal and Raised are read only to derive a percent and never leave the rules.</summary>
public sealed record ProjectFundingSource(
    string Id,
    string ProjectId,
    string ProjectOwnerId,
    string ProjectTitle,
    double Goal,
    double Raised,
    DateTime UpdatedAt)
    : FeedSource(Id)
{
    public override FeedSourceType Kind => FeedSourceType.PROJECT_TOKEN_CONFIG;
}

public sealed record ProjectMemberSource(
    string Id, string ProjectId, string ProjectOwnerId, string ProjectTitle, string UserId, DateTime JoinedAt)
    : FeedSource(Id)
{
    public override FeedSourceType Kind => FeedSourceType.PROJECT_MEMBER;
}

public sealed record ProjectCommentSource(
    string Id,
    string ProjectId,
    string AuthorId,
    string? ParentId,
    CommentTargetType TargetType,
    string TargetId,
    DateTime CreatedAt)
    : FeedSource(Id)
{
    public override FeedSourceType Kind => FeedSourceType.PROJECT_COMMENT;
}

public sealed record GuildFoundedSource(
    string Id, string Name, string OwnerId, DateTime CreatedAt, int Members = 0, int Projects = 0)
    : FeedSource(Id)
{
    public override FeedSourceType Kind => FeedSourceType.GUILD;
}

public sealed record GuildUpdateSource(string Id, string GuildId, string AuthorId, string Title, DateTime CreatedAt)
    : FeedSource(Id)
{
    public override FeedSourceType Kind => FeedSourceType.GUILD_UPDATE;
}

public sealed record GuildMemberSource(
    string Id, string GuildId, string GuildOwnerId, string GuildName, string UserId, DateTime JoinedAt)
    : FeedSource(Id)
{
    public override FeedSourceType Kind => FeedSourceType.GUILD_MEMBER;
}

public sealed record OpportunitySource(
    string Id,
    string Title,
    string PosterId,
    OpportunityStatus Status,
    string? ProjectId,
    string? GuildId,
    DateTime UpdatedAt,
    int Applications = 0,
    bool ProjectPublished = true)
    : FeedSource(Id)
{
    public override FeedSourceType Kind => FeedSourceType.OPPORTUNITY;
}

public sealed record OpportunityUpdateSource(
    string Id,
    string OpportunityId,
    string AuthorId,
    string Title,
    DateTime CreatedAt,
    OpportunityStatus OpportunityStatus,
    string? ProjectId,
    string? GuildId)
    : FeedSource(Id)
{
    public override FeedSourceType Kind => FeedSourceType.OPPORTUNITY_UPDATE;
}

public sealed record OpportunityCommentSource(
    string Id,
    string OpportunityId,
    string AuthorId,
    string? ParentId,
    DateTime CreatedAt,
    OpportunityStatus OpportunityStatus,
    string? ProjectId,
    string? GuildId)
    : FeedSource(Id)
{
    public override FeedSourceType Kind => FeedSourceType.OPPORTUNITY_COMMENT;
}

public sealed record EventSource(
    string Id,
    string Title,
    string OrganizerId,
    EventStatus Status,
    EventVisibility Visibility,
    string? ProjectId,
    string? GuildId,
    DateTime StartDate,
    DateTime UpdatedAt,
    bool ProjectPublished = true)
    : FeedSource(Id)
{
    public override FeedSourceType Kind => FeedSourceType.EVENT;
}

/// <summary>The system lines a projected card carries; member-facing, so "funds"/"units", never "token".</summary>
public static class FeedEnvelopeCopy
{
    public const string ProjectLaunched = "Opened to the public.";
    public const string MilestoneReached = "Reached a milestone.";
    public const string TaskCompleted = "Finished a piece of work.";
    public const string Task = "A task on this project.";
    public const string ProposalOpened = "Opened a proposal.";
    public const string ProductListed = "Listed a product.";
    public const string MemberJoined = "Joined ArdaNova.";
    public const string OpportunityOpened = "Opened a new opportunity.";
    public const string GuildFounded = "Founded a new guild.";
    public const string EventScheduled = "Scheduled an event.";
    public const string JoinedProject = "Joined the project team.";
    public const string JoinedGuild = "Joined the guild.";

    /// <summary>User-written text (updates, comments) is hydrated live from its source, never copied here.</summary>
    public const string HydratedFromSource = "";

    public static string FundingProgress(int percent) => $"Reached {percent}% of its funding goal.";
}

/// <summary>What becomes a feed envelope, who may see it, and when it must go; see Feed/AGENTS.md §Mapping.</summary>
public static partial class FeedProjectionRules
{
    /// <summary>The funding marks a card is written for; only the highest one reached is projected.</summary>
    public static readonly IReadOnlyList<int> FundingThresholds = [25, 50, 75, 100];

    /// <summary>The envelope a source row should have, or null while it should have none.</summary>
    public static FeedEnvelope? Enter(FeedSource source) => source switch
    {
        ProjectLaunchSource project => project.PublishedAt is { } publishedAt && project.Status != ProjectStatus.DRAFT
            ? Envelope(PostType.PROJECT_LAUNCHED, project, PostVisibility.PUBLIC, project.OwnerId, publishedAt,
                project.Title, FeedEnvelopeCopy.ProjectLaunched, null, FactsOf(project))
            : null,

        ProjectUpdateSource update => Envelope(PostType.PROJECT_UPDATE, update, PostVisibility.PUBLIC,
            update.AuthorId, update.CreatedAt, update.Title, FeedEnvelopeCopy.HydratedFromSource, null),

        // A milestone, a funding mark and a joined member are history of their project or guild: ActivitiesOf folds
        // them into its card; they never earn a card of their own (Feed/AGENTS.md §S2).
        ProjectMilestoneSource or ProjectFundingSource or ProjectMemberSource or GuildMemberSource => null,

        // Every task earns its card the moment it exists (open) and keeps it as it is claimed, reviewed and done.
        ProjectTaskSource task => Envelope(PostType.TASK_COMPLETED, task, Scoped(PostVisibility.PUBLIC, task.ProjectId, task.ProjectPublished),
            CreditFor(task.AssigneeId, task.ProjectOwnerId), TaskOpenedAt(task),
            task.Title, FeedEnvelopeCopy.Task, null, FactsOf(task)),

        ProjectCommentSource comment => comment.ParentId is not null
            ? null
            : Envelope(PostType.DISCUSSION, comment, DiscussionVisibility(comment.TargetType), comment.AuthorId,
                comment.CreatedAt, null, FeedEnvelopeCopy.HydratedFromSource,
                JsonSerializer.Serialize(new
                {
                    thread = new
                    {
                        source = nameof(FeedSourceType.PROJECT_COMMENT),
                        targetType = comment.TargetType.ToString(),
                        targetId = comment.TargetId,
                        commentId = comment.Id,
                    },
                })),

        GuildFoundedSource guild => Envelope(PostType.GUILD_FOUNDED, guild, PostVisibility.PUBLIC, guild.OwnerId,
            guild.CreatedAt, guild.Name, FeedEnvelopeCopy.GuildFounded, null, FactsOf(guild)),

        GuildUpdateSource update => Envelope(PostType.GUILD_UPDATE, update, PostVisibility.PUBLIC, update.AuthorId,
            update.CreatedAt, update.Title, FeedEnvelopeCopy.HydratedFromSource, null),

        OpportunitySource opportunity => opportunity.Status == OpportunityStatus.OPEN
            ? Envelope(PostType.OPPORTUNITY_OPENED, opportunity,
                Scoped(PostVisibility.PUBLIC, opportunity.ProjectId, opportunity.ProjectPublished), opportunity.PosterId,
                opportunity.UpdatedAt, opportunity.Title, FeedEnvelopeCopy.OpportunityOpened, null, FactsOf(opportunity))
            : null,

        OpportunityUpdateSource update => update.OpportunityStatus == OpportunityStatus.DRAFT
            ? null
            : Envelope(PostType.OPPORTUNITY_UPDATE, update, PostVisibility.PUBLIC, update.AuthorId, update.CreatedAt,
                update.Title, FeedEnvelopeCopy.HydratedFromSource, null),

        OpportunityCommentSource comment => comment.ParentId is not null
            || comment.OpportunityStatus == OpportunityStatus.DRAFT
            ? null
            : Envelope(PostType.DISCUSSION, comment, PostVisibility.PUBLIC, comment.AuthorId, comment.CreatedAt, null,
                FeedEnvelopeCopy.HydratedFromSource,
                JsonSerializer.Serialize(new
                {
                    thread = new
                    {
                        source = nameof(FeedSourceType.OPPORTUNITY_COMMENT),
                        opportunityId = comment.OpportunityId,
                        commentId = comment.Id,
                    },
                })),

        EventSource evt => evt.Status is EventStatus.SCHEDULED or EventStatus.LIVE
            && EventAudience(evt) is { } audience
            ? Envelope(PostType.EVENT_SCHEDULED, evt, Scoped(audience, evt.ProjectId, evt.ProjectPublished), evt.OrganizerId, evt.UpdatedAt, evt.Title,
                FeedEnvelopeCopy.EventScheduled,
                JsonSerializer.Serialize(new { startsAt = evt.StartDate }), FactsOf(evt))
            : null,

        _ => throw new ArgumentOutOfRangeException(nameof(source), source.Kind, "No feed rule for this source."),
    };

    /// <summary>
    /// The rows a source's card points at NOW, whether or not it still earns a card. The one place targets are
    /// derived, so <see cref="Enter"/> and the cycle's "has this card moved?" check can never disagree.
    /// </summary>
    public static FeedEnvelopeTargets TargetsOf(FeedSource source) => source switch
    {
        ProjectLaunchSource project => new(ProjectId: project.Id),
        ProjectUpdateSource update => new(ProjectId: update.ProjectId),
        ProjectMilestoneSource milestone => new(ProjectId: milestone.ProjectId),
        ProjectTaskSource task => new(ProjectId: task.ProjectId),
        ProjectFundingSource funding => new(ProjectId: funding.ProjectId),
        ProjectMemberSource member => new(ProjectId: member.ProjectId),
        ProjectCommentSource comment => new(ProjectId: comment.ProjectId),
        GuildFoundedSource guild => new(GuildId: guild.Id),
        GuildUpdateSource update => new(GuildId: update.GuildId),
        GuildMemberSource member => new(GuildId: member.GuildId),
        OpportunitySource opportunity => new(opportunity.ProjectId, opportunity.GuildId, OpportunityId: opportunity.Id),
        OpportunityUpdateSource update => new(update.ProjectId, update.GuildId, OpportunityId: update.OpportunityId),
        OpportunityCommentSource comment => new(comment.ProjectId, comment.GuildId, OpportunityId: comment.OpportunityId),
        EventSource evt => new(evt.ProjectId, evt.GuildId, EventId: evt.Id),
        _ => throw new ArgumentOutOfRangeException(nameof(source), source.Kind, "No feed targets for this source."),
    };

    /// <summary>The tags a source's card carries: read from its own copy, so an edit re-tags the card.</summary>
    public static string[] HashtagsOf(FeedSource source) => Hashtags.Extract(source.Copy);

    /// <summary>
    /// The stored envelopes of one kind among <paramref name="sourceIds"/>. An equality on sourceType (never
    /// "IS NOT NULL") so Postgres can seek the (sourceType, sourceId) unique index; see Feed/AGENTS.md §Windows.
    /// </summary>
    public static Expression<Func<Post, bool>> IsEnvelopeOf(FeedSourceType kind, string[] sourceIds)
        => post => post.sourceType == kind && sourceIds.Contains(post.sourceId!);

    /// <summary>The audience an existing envelope should have now, or null when it must be removed.</summary>
    /// <remarks>Wider than <see cref="Enter"/> on purpose: an opportunity that has closed or an event that has
    /// finished really did open or happen. Never wider on privacy - a draft or invite-only row always goes.</remarks>
    public static PostVisibility? Retain(FeedSource source) => source switch
    {
        OpportunitySource opportunity => opportunity.Status == OpportunityStatus.DRAFT
            ? null
            : Scoped(PostVisibility.PUBLIC, opportunity.ProjectId, opportunity.ProjectPublished),
        EventSource evt => evt.Status is EventStatus.DRAFT or EventStatus.CANCELLED
            ? null
            : EventAudience(evt) is { } audience ? Scoped(audience, evt.ProjectId, evt.ProjectPublished) : null,
        // A task keeps its card for good: finished work is still the task's page.
        ProjectTaskSource task => Scoped(PostVisibility.PUBLIC, task.ProjectId, task.ProjectPublished),
        _ => Enter(source)?.Visibility,
    };

    /// <summary>The id of the source row inside a key; a funding key carries its threshold after the row id.</summary>
    public static string RowIdOf(FeedSourceKey key)
    {
        if (key.SourceType != FeedSourceType.PROJECT_TOKEN_CONFIG)
            return key.SourceId;

        var separator = key.SourceId.LastIndexOf(':');
        return separator > 0 ? key.SourceId[..separator] : key.SourceId;
    }

    /// <summary>The funding key: sourceId = "{configId}:{percent}", one envelope per mark.</summary>
    public static FeedSourceKey FundingKey(string configId, int percent)
        => new(FeedSourceType.PROJECT_TOKEN_CONFIG, $"{configId}:{percent}");

    /// <summary>The highest funding mark reached, or null when no goal is set or the figures are unreadable.</summary>
    public static int? HighestFundingThreshold(double goal, double raised)
    {
        // ProjectFundingLedger is the one place the goal/raise pair is interpreted.
        var config = new ProjectTokenConfig { fundingGoal = goal, fundingRaised = raised };
        if (!ProjectFundingLedger.TryRead(config, out var figures) || !figures.GoalIsSet || figures.RaisedIsBroken)
            return null;
        if (figures.GoalIsMet)
            return FundingThresholds[^1];

        var percent = figures.RaisedUsd * 100m / figures.GoalUsd;
        int? reached = null;
        foreach (var threshold in FundingThresholds)
        {
            if (percent >= threshold)
                reached = threshold;
        }

        return reached;
    }

    /// <summary>
    /// An envelope whose defining target FK is NULL: that row was deleted (the FKs are ON DELETE SET NULL),
    /// so the envelope is as gone as its source.
    /// </summary>
    public static readonly Expression<Func<Post, bool>> HasLostItsTarget = post =>
        (post.projectId == null
            && (post.sourceType == FeedSourceType.PROJECT
                || post.sourceType == FeedSourceType.PROJECT_UPDATE
                || post.sourceType == FeedSourceType.PROJECT_MILESTONE
                || post.sourceType == FeedSourceType.PROJECT_TASK
                || post.sourceType == FeedSourceType.PROJECT_TOKEN_CONFIG
                || post.sourceType == FeedSourceType.PROJECT_MEMBER
                || post.sourceType == FeedSourceType.PROJECT_COMMENT))
        || (post.guildId == null
            && (post.sourceType == FeedSourceType.GUILD
                || post.sourceType == FeedSourceType.GUILD_UPDATE
                || post.sourceType == FeedSourceType.GUILD_MEMBER))
        || (post.opportunityId == null
            && (post.sourceType == FeedSourceType.OPPORTUNITY
                || post.sourceType == FeedSourceType.OPPORTUNITY_UPDATE
                || post.sourceType == FeedSourceType.OPPORTUNITY_COMMENT))
        || (post.eventId == null && post.sourceType == FeedSourceType.EVENT)
        || (post.projectId == null
            && (post.subjectKind == FeedSubjectKind.PROPOSAL || post.subjectKind == FeedSubjectKind.PRODUCT));

    /// <summary>The Post row an envelope is stored as; counters start at zero like any new post.</summary>
    public static Post ToPost(FeedEnvelope envelope, DateTime projectedAt) => new()
    {
        id = Guid.NewGuid().ToString(),
        authorId = envelope.AuthorId,
        projectId = envelope.Targets.ProjectId,
        guildId = envelope.Targets.GuildId,
        opportunityId = envelope.Targets.OpportunityId,
        eventId = envelope.Targets.EventId,
        type = envelope.Type,
        visibility = envelope.Visibility,
        title = envelope.Title,
        content = envelope.Content,
        metadata = envelope.Metadata,
        sourceType = envelope.Key?.SourceType,
        sourceId = envelope.Key?.SourceId,
        hashtags = envelope.Hashtags?.ToArray() ?? [],
        likesCount = 0,
        commentsCount = 0,
        sharesCount = 0,
        viewsCount = 0,
        isPinned = false,
        isTrending = false,
        trendingScore = 0,
        createdAt = envelope.OccurredAt,
        updatedAt = projectedAt,
        subjectKind = envelope.Subject?.Ref.Kind ?? FeedSubjectKind.NOTE,
        subjectId = envelope.Subject?.Ref.Id,
        lastActivityAt = envelope.Subject?.LastActivityAt ?? envelope.OccurredAt,
        activityState = envelope.Subject?.State,
        activityCount = envelope.Subject?.Activities.Count ?? 0,
        snapshot = envelope.Subject is { } subject ? FeedSnapshots.WithState(subject.Snapshot, subject.State) : null,
    };

    /// <summary>Project- and milestone-level talk is public; talk on backlog work stays with the team.</summary>
    private static PostVisibility DiscussionVisibility(CommentTargetType target)
        => target is CommentTargetType.PROJECT or CommentTargetType.MILESTONE
            ? PostVisibility.PUBLIC
            : PostVisibility.PROJECT_MEMBERS;

    /// <summary>An event's own audience; INVITE_ONLY, or a members-only event with no scope, has no feed audience.</summary>
    private static PostVisibility? EventAudience(EventSource evt) => evt.Visibility switch
    {
        EventVisibility.PUBLIC => PostVisibility.PUBLIC,
        EventVisibility.PROJECT_MEMBERS when !string.IsNullOrWhiteSpace(evt.ProjectId) => PostVisibility.PROJECT_MEMBERS,
        EventVisibility.GUILD_MEMBERS when !string.IsNullOrWhiteSpace(evt.GuildId) => PostVisibility.GUILD_MEMBERS,
        _ => null,
    };

    /// <summary>Finished work is credited to whoever was assigned it; unassigned work to the project's founder.</summary>
    private static string CreditFor(string? assigneeId, string projectOwnerId)
        => string.IsNullOrWhiteSpace(assigneeId) ? projectOwnerId : assigneeId;

    private static FeedEnvelope Envelope(
        PostType type,
        FeedSource source,
        PostVisibility visibility,
        string authorId,
        DateTime occurredAt,
        string? title,
        string content,
        string? metadata,
        FeedCardFacts? facts = null)
        => new(type, new FeedSourceKey(source.Kind, source.Id), visibility, authorId, occurredAt, title, content,
            metadata, TargetsOf(source), HashtagsOf(source), facts is null ? null : InitialSubject(facts));
}
