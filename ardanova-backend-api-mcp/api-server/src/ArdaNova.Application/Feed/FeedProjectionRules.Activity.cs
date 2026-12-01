namespace ArdaNova.Application.Feed;

using System.Linq.Expressions;
using System.Text.Json;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using TaskStatus = ArdaNova.Domain.Models.Enums.TaskStatus;

/// <summary>Subjects, states and folded activity: one card per object; see Feed/AGENTS.md §S2.</summary>
public static partial class FeedProjectionRules
{
    /// <summary>Cards the projector owns: those with a source type, and every card about an object (never a NOTE).</summary>
    public static readonly Expression<Func<Post, bool>> IsProjectorCard = post =>
        post.sourceType != null
        || (post.subjectKind != null && post.subjectKind != FeedSubjectKind.NOTE);

    /// <summary>
    /// No PUBLIC card while the parent project is unpublished or DRAFT (the publish lane's rule, so the two writers never
    /// disagree): such a card is the project team's until it is published, then widens again.
    /// </summary>
    public static PostVisibility Scoped(PostVisibility audience, string? projectId, bool projectPublished)
        => !projectPublished && !string.IsNullOrWhiteSpace(projectId) && audience == PostVisibility.PUBLIC
            ? PostVisibility.PROJECT_MEMBERS
            : audience;

    /// <summary>The kinds with no card of their own: their rows are history folded into a parent's card.</summary>
    public static bool FoldsIntoParent(FeedSourceType kind)
        => kind is FeedSourceType.PROJECT_MILESTONE or FeedSourceType.PROJECT_TOKEN_CONFIG
            or FeedSourceType.PROJECT_MEMBER or FeedSourceType.GUILD_MEMBER;

    /// <summary>The subject kinds read through <see cref="IFeedSourceReader.ReadSubjectsChangedSinceAsync"/>: no source type exists for them.</summary>
    public static readonly IReadOnlyList<FeedSubjectKind> SubjectOnlyKinds =
        [FeedSubjectKind.MEMBER, FeedSubjectKind.PROPOSAL, FeedSubjectKind.PRODUCT];

    /// <summary>A public help request its task's card carries as activity (retracted from the feed, still its author's).</summary>
    public static bool IsAbsorbedAsk(Post post)
        => post.type == PostType.HELP_WANTED && post.retractedAt != null && post.activityState == FeedStates.Absorbed
            && post.visibility == PostVisibility.PUBLIC;

    private static readonly Func<Post, bool> IsProjectorCardCheck = IsProjectorCard.Compile();

    /// <summary>
    /// In-memory form of <see cref="IsProjectorCard"/>: true for a card the system wrote (so a person cannot edit,
    /// delete or own it). MEMBER, PROPOSAL and PRODUCT cards have no source type, so a check on sourceType alone misses them.
    /// </summary>
    public static bool IsProjectorWritten(Post post) => IsProjectorCardCheck(post);

    /// <summary>The object a source's own card is about; null for notes (updates, comments) and for history rows (milestone, member, funding).</summary>
    public static FeedSubjectRef? SubjectOf(FeedSource source) => source switch
    {
        ProjectLaunchSource project => new(FeedSubjectKind.PROJECT, project.Id),
        ProjectTaskSource task => new(FeedSubjectKind.TASK, task.Id),
        GuildFoundedSource guild => new(FeedSubjectKind.GUILD, guild.Id),
        OpportunitySource opportunity => new(FeedSubjectKind.OPPORTUNITY, opportunity.Id),
        EventSource evt => new(FeedSubjectKind.EVENT, evt.Id),
        _ => null,
    };

    /// <summary>The source type whose row a subject's card is read from; null for the kinds without one.</summary>
    public static FeedSourceType? CanonicalSourceType(FeedSubjectKind? kind) => kind switch
    {
        FeedSubjectKind.PROJECT => FeedSourceType.PROJECT,
        FeedSubjectKind.TASK => FeedSourceType.PROJECT_TASK,
        FeedSubjectKind.GUILD => FeedSourceType.GUILD,
        FeedSubjectKind.OPPORTUNITY => FeedSourceType.OPPORTUNITY,
        FeedSubjectKind.EVENT => FeedSourceType.EVENT,
        _ => null,
    };

    /// <summary>Everything the rules say about one source's card, judged together so Enter, Retain and the state cannot drift.</summary>
    public static FeedCardEvaluation Evaluate(FeedSource source)
        => new(Enter(source), Retain(source), TargetsOf(source), HashtagsOf(source), FactsOf(source));

    /// <summary>The same for a subject-only kind (member, proposal, product).</summary>
    public static FeedCardEvaluation Evaluate(FeedSubjectSource source)
        => new(Enter(source), Retain(source), TargetsOf(source), HashtagsOf(source), FactsOf(source));

    /// <summary>The state a source's card should show NOW, and the snapshot beside it; null while the source has no card.</summary>
    public static FeedCardFacts? FactsOf(FeedSource source) => source switch
    {
        ProjectLaunchSource { PublishedAt: { } publishedAt } project when project.Status != ProjectStatus.DRAFT => new(
            new(FeedSubjectKind.PROJECT, project.Id),
            FeedStates.Published,
            JsonSerializer.Serialize(new { title = project.Title, members = project.Members }),
            publishedAt, publishedAt, project.OwnerId, null),

        ProjectTaskSource task => TaskFacts(task),

        GuildFoundedSource guild => new(
            new(FeedSubjectKind.GUILD, guild.Id),
            FeedStates.Founded,
            JsonSerializer.Serialize(new { name = guild.Name, members = guild.Members, projects = guild.Projects }),
            guild.CreatedAt, guild.CreatedAt, guild.OwnerId, null),

        OpportunitySource opportunity when OpportunityState(opportunity.Status) is { } state => new(
            new(FeedSubjectKind.OPPORTUNITY, opportunity.Id),
            state,
            JsonSerializer.Serialize(new { title = opportunity.Title, applications = opportunity.Applications }),
            opportunity.UpdatedAt, opportunity.UpdatedAt, opportunity.PosterId, null),

        EventSource evt when EventState(evt.Status) is { } state => new(
            new(FeedSubjectKind.EVENT, evt.Id),
            state,
            JsonSerializer.Serialize(new { title = evt.Title, startsAt = evt.StartDate }),
            evt.UpdatedAt, evt.UpdatedAt, evt.OrganizerId, null),

        _ => null,
    };

    /// <summary>The history a source folds into ANOTHER object's card (milestone, funding mark, new member, guild project, help request).</summary>
    public static IReadOnlyList<FeedActivityWrite> ActivitiesOf(FeedSource source)
    {
        switch (source)
        {
            case ProjectMilestoneSource { CompletedAt: { } completedAt } milestone:
            {
                var project = new FeedSubjectRef(FeedSubjectKind.PROJECT, milestone.ProjectId);
                return [Folded(project, FeedActivityKinds.Milestone, FeedStates.MilestoneCompleted,
                    CreditFor(milestone.AssigneeId, milestone.ProjectOwnerId), completedAt, milestone.Id)];
            }

            case ProjectFundingSource funding when HighestFundingThreshold(funding.Goal, funding.Raised) is { } percent:
            {
                var project = new FeedSubjectRef(FeedSubjectKind.PROJECT, funding.ProjectId);
                return [Folded(project, FeedActivityKinds.Funding, FeedStates.Funding(percent),
                    funding.ProjectOwnerId, funding.UpdatedAt, null)];
            }

            case ProjectMemberSource member when member.UserId != member.ProjectOwnerId:
            {
                var project = new FeedSubjectRef(FeedSubjectKind.PROJECT, member.ProjectId);
                return [Folded(project, FeedActivityKinds.MemberJoined, FeedStates.MemberJoined,
                    member.UserId, member.JoinedAt, member.Id)];
            }

            case GuildMemberSource member when member.UserId != member.GuildOwnerId:
            {
                var guild = new FeedSubjectRef(FeedSubjectKind.GUILD, member.GuildId);
                return [Folded(guild, FeedActivityKinds.MemberJoined, FeedStates.MemberJoined,
                    member.UserId, member.JoinedAt, member.Id)];
            }

            case ProjectLaunchSource { PublishedAt: { } publishedAt, AssignedGuildId: { } guildId, Status: not ProjectStatus.DRAFT } project:
            {
                var guild = new FeedSubjectRef(FeedSubjectKind.GUILD, guildId);
                var addedAt = project.UpdatedAt == default ? publishedAt : project.UpdatedAt;
                return [Folded(guild, FeedActivityKinds.ProjectAdded, FeedStates.ProjectAdded,
                    project.OwnerId, addedAt, project.Id)];
            }

            case ProjectTaskSource { HelpPostId: { } helpPostId } task:
            {
                // A flag on the task's card, not a state: asking for help does not move the task.
                var subject = new FeedSubjectRef(FeedSubjectKind.TASK, task.Id);
                return [new FeedActivityWrite(
                    subject, FeedActivityKinds.HelpRequested, null, SetsState: false, GuardsState: false,
                    task.HelpAuthorId, task.HelpRequestedAt ?? Updated(task),
                    FeedActivityKeys.Child(subject, FeedActivityKinds.HelpRequested, helpPostId))];
            }

            default:
                return [];
        }
    }

    /// <summary>The task rows whose help request is gone (withdrawn, deleted or made private): their cards drop the help state.</summary>
    public static string? TaskWithoutHelp(FeedSource source) => source is ProjectTaskSource { HelpPostId: null } task ? task.Id : null;

    /// <summary>The help-request post a task's card absorbs: that post stops being a second card once the activity is written.</summary>
    public static string? HelpPostOf(FeedSource source) => (source as ProjectTaskSource)?.HelpPostId;

    /// <summary>
    /// The state to move a card to, or null for no move. A card with no state yet is adopted, not moved; a reopened
    /// task reads REOPENED once and then counts as open, so it is not moved again next cycle.
    /// </summary>
    public static string? TransitionTarget(string? stored, string desired)
    {
        if (stored is null)
            return null;
        var effective = stored == FeedStates.Reopened ? FeedStates.Open : stored;
        if (effective == desired)
            return null;
        return stored == FeedStates.Completed && desired == FeedStates.Open ? FeedStates.Reopened : desired;
    }

    /// <summary>The own-state activity that moves a card to <paramref name="state"/>, as the cycle writes it on a transition.</summary>
    public static FeedActivityWrite StateChange(FeedCardFacts facts, string state, DateTime occurredAt)
        => new(
            facts.Ref, FeedActivityKinds.State, state, SetsState: true, GuardsState: true, facts.ActorId, occurredAt,
            FeedActivityKeys.State(facts.Ref, state, occurredAt), facts.CreditAuthorId);

    private static FeedCardSubject InitialSubject(FeedCardFacts facts)
        => new(facts.Ref, facts.State, facts.Snapshot, facts.FirstAt,
            [StateChange(facts, facts.State, facts.FirstAt)]);

    private static FeedActivityWrite Folded(
        FeedSubjectRef subject, string kind, string state, string? actorId, DateTime occurredAt, string? discriminator)
        => new(subject, kind, state, SetsState: true, GuardsState: false, actorId, occurredAt,
            FeedActivityKeys.Child(subject, state, discriminator));

    private static FeedCardFacts TaskFacts(ProjectTaskSource task)
    {
        var state = task.CompletedAt is not null || task.Status == TaskStatus.COMPLETED ? FeedStates.Completed
            : task.Status == TaskStatus.REVIEW ? FeedStates.InReview
            : !string.IsNullOrWhiteSpace(task.AssigneeId) || task.Status == TaskStatus.IN_PROGRESS ? FeedStates.Claimed
            : FeedStates.Open;
        var changedAt = state == FeedStates.Completed ? task.CompletedAt ?? Updated(task) : Updated(task);
        return new FeedCardFacts(
            new(FeedSubjectKind.TASK, task.Id),
            state,
            // helpWanted is the help state a card shows: an ask exists (public, live or absorbed) and the task is not done.
            JsonSerializer.Serialize(new
            {
                title = task.Title,
                paid = task.Paid,
                estimatedHours = task.EstimatedHours,
                helpWanted = task.HelpPostId is not null && state != FeedStates.Completed,
            }),
            changedAt,
            state == FeedStates.Open ? TaskOpenedAt(task) : changedAt,
            string.IsNullOrWhiteSpace(task.AssigneeId) ? task.ProjectOwnerId : task.AssigneeId,
            state == FeedStates.Completed ? CreditFor(task.AssigneeId, task.ProjectOwnerId) : null);
    }

    /// <summary>The card's own date: when the task was created (finished work keeps its finishing date when that is all there is).</summary>
    private static DateTime TaskOpenedAt(ProjectTaskSource task)
        => task.CreatedAt != default ? task.CreatedAt : task.CompletedAt ?? task.UpdatedAt;

    private static DateTime Updated(ProjectTaskSource task) => task.UpdatedAt != default ? task.UpdatedAt : TaskOpenedAt(task);

    private static string? OpportunityState(OpportunityStatus status) => status switch
    {
        OpportunityStatus.OPEN or OpportunityStatus.IN_REVIEW => FeedStates.Open,
        OpportunityStatus.FILLED => FeedStates.Filled,
        OpportunityStatus.CLOSED or OpportunityStatus.CANCELLED => FeedStates.Closed,
        _ => null,
    };

    private static string? EventState(EventStatus status) => status switch
    {
        EventStatus.SCHEDULED => FeedStates.Scheduled,
        EventStatus.LIVE => FeedStates.Live,
        EventStatus.COMPLETED => FeedStates.Ended,
        _ => null,
    };
}
