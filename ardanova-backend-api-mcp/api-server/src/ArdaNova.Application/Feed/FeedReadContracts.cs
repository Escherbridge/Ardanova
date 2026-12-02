namespace ArdaNova.Application.Feed;

using ArdaNova.Application.DTOs;
using ArdaNova.Application.Tasks;
using ArdaNova.Domain.Models.Enums;
using TaskStatus = ArdaNova.Domain.Models.Enums.TaskStatus;

/// <summary>
/// The feed's reads that are not the post rows themselves: the viewer's graph, names for cards and reasons, the
/// vocabulary and engagement counts. Pure data access - every visibility rule stays in <see cref="FeedService"/>.
/// </summary>
public interface IFeedReadStore
{
    /// <summary>What the viewer follows, belongs to and has engaged with.</summary>
    Task<FeedViewerFacts> ReadViewerAsync(string viewerId, CancellationToken ct = default);

    /// <summary>Every active TaxonomyTerm, for the canonical tag layer and sector labels.</summary>
    Task<IReadOnlyList<FeedTaxonomyTerm>> ReadTaxonomyAsync(CancellationToken ct = default);

    /// <summary>Titles and names for the rows a page of cards points at; a missing row is simply absent.</summary>
    Task<FeedNames> ReadNamesAsync(FeedNameRequest request, CancellationToken ct = default);

    /// <summary>The claim facts of the tasks HELP_WANTED cards ask for, by task id; a deleted task is simply absent.</summary>
    Task<IReadOnlyDictionary<string, FeedHelpTask>> ReadHelpTasksAsync(
        IReadOnlyCollection<string> taskIds,
        CancellationToken ct = default);

    /// <summary>Replies under each root comment of a DISCUSSION card's native thread, by root comment id.</summary>
    Task<IReadOnlyDictionary<string, int>> ReadThreadReplyCountsAsync(
        FeedSourceType kind,
        IReadOnlyCollection<string> rootCommentIds,
        CancellationToken ct = default);

    /// <summary>
    /// The viewer's own objects as deferred queries, so a view filter composes them into the page SQL as subqueries.
    /// Nothing executes here and nothing is a visibility decision: every use sits behind the read gate.
    /// </summary>
    FeedViewerObjects ObjectsOf(string viewerId);

    /// <summary>
    /// The latest activity of each post: the newest three rows and the newest significant transition (state set).
    /// Raw: the actor ids and names are filtered per viewer by <see cref="FeedService"/>.
    /// </summary>
    Task<IReadOnlyDictionary<string, FeedPostActivity>> ReadActivityAsync(
        IReadOnlyCollection<string> postIds,
        CancellationToken ct = default);

    /// <summary>
    /// Public facts of the objects behind the given cards, read from the objects themselves. The caller passes only cards that
    /// passed the read gate and the re-read in this request; this method decides nothing about visibility.
    /// </summary>
    Task<IReadOnlyDictionary<string, FeedDetailDto>> ReadDetailsAsync(
        IReadOnlyCollection<FeedDetailRequest> requests,
        CancellationToken ct = default);

    /// <summary>Active Tag rows for the given slugs (public vocabulary, never a gate); unknown slugs are absent.</summary>
    Task<IReadOnlyDictionary<string, FeedTagDto>> ReadTagsAsync(IReadOnlyCollection<string> slugs, CancellationToken ct = default);

    /// <summary>Ids of the tasks on the given projects, as a deferred subquery (the subject gate for TASK cards).</summary>
    IQueryable<string> TaskIdsOnProjects(IQueryable<string> projectIds);

    /// <summary>Significant transitions per post inside [from, to], for the ranker's state boost; a post with none is absent.</summary>
    Task<IReadOnlyDictionary<string, int>> ReadTransitionCountsAsync(
        IReadOnlyCollection<string> postIds,
        DateTime from,
        DateTime to,
        CancellationToken ct = default);

    /// <summary>Ids of posts with a significant transition inside [from, to] (a deferred query, for the needs-you view).</summary>
    IQueryable<string> RaisedPostIds(DateTime from, DateTime to);

    /// <summary>The project each PROJECT, TASK, OPPORTUNITY, EVENT, PROPOSAL or PRODUCT subject hangs off (a project is its own; "" = none, e.g. a guild event); a missing object is absent.</summary>
    Task<IReadOnlyDictionary<(FeedSubjectKind Kind, string Id), string>> ReadSubjectProjectsAsync(
        IReadOnlyCollection<(FeedSubjectKind Kind, string Id)> subjects,
        CancellationToken ct = default);

    /// <summary>The PROJECT, TASK, OPPORTUNITY, EVENT and GUILD subjects among these that still exist; a deleted object is absent.</summary>
    Task<IReadOnlySet<(FeedSubjectKind Kind, string Id)>> ReadExistingSubjectsAsync(
        IReadOnlyCollection<(FeedSubjectKind Kind, string Id)> subjects,
        CancellationToken ct = default);

    /// <summary>Ids of every live (not retracted) post, in id order, for the quality pass to batch over.</summary>
    Task<IReadOnlyList<string>> ReadScorablePostIdsAsync(CancellationToken ct = default);

    /// <summary>The allowed quality signals (and the stored score) for a batch of posts.</summary>
    Task<IReadOnlyList<FeedQualityRow>> ReadQualitySignalsAsync(
        IReadOnlyCollection<string> postIds,
        CancellationToken ct = default);
}

/// <summary>What the viewer owns, is assigned to, or may act on, as subqueries (see <see cref="IFeedReadStore.ObjectsOf"/>).</summary>
/// <param name="MemberProjectIds">Projects the viewer created or is a member of.</param>
/// <param name="MemberGuildIds">Guilds the viewer owns or is a member of.</param>
/// <param name="OwnedProjectIds">Projects the viewer created.</param>
/// <param name="OwnedGuildIds">Guilds the viewer owns.</param>
/// <param name="OwnedOpportunityIds">Opportunities the viewer posted.</param>
/// <param name="OwnedEventIds">Events the viewer organizes.</param>
/// <param name="AssignedTaskIds">Tasks assigned to the viewer, in any state.</param>
/// <param name="ActionableTaskIds">Tasks assigned to the viewer that are not finished (TODO, IN_PROGRESS, REVIEW, BLOCKED).</param>
public sealed record FeedViewerObjects(
    IQueryable<string> MemberProjectIds,
    IQueryable<string> MemberGuildIds,
    IQueryable<string> OwnedProjectIds,
    IQueryable<string> OwnedGuildIds,
    IQueryable<string> OwnedOpportunityIds,
    IQueryable<string> OwnedEventIds,
    IQueryable<string> AssignedTaskIds,
    IQueryable<string> ActionableTaskIds);

/// <summary>A card whose object's public facts are wanted: the card's subject kind and the object's id.</summary>
public sealed record FeedDetailRequest(string PostId, FeedSubjectKind Kind, string ObjectId);

/// <summary>One FeedActivity row with its actor's raw display name (a viewer may not be allowed to see it).</summary>
/// <param name="Text">FeedActivity.text: the author's words on a SHARED or INTRODUCED row; never read for any other kind.</param>
public sealed record FeedActivityRow(string Kind, string? State, string? ActorId, string? ActorName, DateTime OccurredAt, string? Text = null);

/// <param name="Latest">Newest first, at most three.</param>
/// <param name="LatestTransition">The newest row that carries a state (a significant transition), if any.</param>
/// <param name="HelpRequest">The newest HELP_REQUESTED activity when no HELP_WITHDRAWN follows it: the task is asking for help (and who asked).</param>
/// <param name="VisibleCount">Rows of every kind except the hidden ones (moderation, help withdrawn); the only count a card may show.</param>
public sealed record FeedPostActivity(IReadOnlyList<FeedActivityRow> Latest, FeedActivityRow? LatestTransition, FeedActivityRow? HelpRequest = null, int VisibleCount = 0);

/// <summary>Which FeedActivity rows are state transitions (and so lift a card); one definition for SQL and memory.</summary>
public static class FeedActivityRules
{
    /// <summary>Activity kinds that never count as a transition even if a writer gave them a state (a share, a help request, an edit).</summary>
    private static readonly string[] Plain = ["SHARED", "INTRODUCED", "COMMENT", "REPLY", "NOTE", "HELP_REQUESTED", "HELP_WITHDRAWN", "UPDATED", "MODERATED", "MODERATION_LIFTED"];

    /// <summary>Operator rows that are never shown as activity (the card is retracted while moderated).</summary>
    public static readonly string[] Hidden = ["MODERATED", "MODERATION_LIFTED", "HELP_WITHDRAWN"];

    /// <summary>A transition carries a state and is not plain activity.</summary>
    public static System.Linq.Expressions.Expression<Func<ArdaNova.Domain.Models.Entities.FeedActivity, bool>> IsTransition { get; }
        = activity => activity.state != null && activity.state != "" && !Plain.Contains(activity.kind);
}

/// <param name="ProjectSectors">Sector codes of projects the viewer follows, created or works on.</param>
/// <param name="EngagedHashtags">Tags on the viewer's most recent posts written, liked or replied to.</param>
/// <param name="SkillNames">The viewer's UserSkill names, free text.</param>
public sealed record FeedViewerFacts(
    IReadOnlySet<string> FollowedProjects,
    IReadOnlySet<string> MemberProjects,
    IReadOnlySet<string> FollowedGuilds,
    IReadOnlySet<string> MemberGuilds,
    IReadOnlySet<string> FollowedPeople,
    IReadOnlyList<string> ProjectSectors,
    IReadOnlyList<string> EngagedHashtags,
    IReadOnlyList<string> SkillNames);

public sealed record FeedNameRequest(
    IReadOnlyCollection<string> ProjectIds,
    IReadOnlyCollection<string> GuildIds,
    IReadOnlyCollection<string> OpportunityIds,
    IReadOnlyCollection<string> EventIds,
    IReadOnlyCollection<string> PersonIds);

public sealed record FeedProjectName(string Id, string Title, string Slug, string? Summary, IReadOnlyList<string> Sectors);

public sealed record FeedGuildName(string Id, string Name, string Slug);

public sealed record FeedPersonName(string Id, string? Name, string? Image);

public sealed record FeedEventName(string Id, string Title, DateTime StartsAt);

public sealed record FeedOpportunityName(string Id, string Title, string Slug);

public sealed record FeedNames(
    IReadOnlyDictionary<string, FeedProjectName> Projects,
    IReadOnlyDictionary<string, FeedGuildName> Guilds,
    IReadOnlyDictionary<string, FeedOpportunityName> Opportunities,
    IReadOnlyDictionary<string, FeedEventName> Events,
    IReadOnlyDictionary<string, FeedPersonName> People);

/// <summary>A HELP_WANTED card's task as the card and the claim rule read it; see Feed/AGENTS.md §Help wanted.</summary>
/// <param name="HasAgreement">A TaskCommerceAgreement row exists for the task (any status), as TaskService.AssignAsync reads it.</param>
public sealed record FeedHelpTask(
    string Id,
    string ProjectId,
    string? AssigneeId,
    string? AssigneeName,
    TaskStatus Status,
    EscrowStatus EscrowStatus,
    bool HasAgreement,
    decimal? EquityReward)
{
    /// <summary>OPEN while unassigned and not completed, PICKED_UP once assigned, DONE when COMPLETED.</summary>
    public FeedTaskState State => Status == TaskStatus.COMPLETED ? FeedTaskState.DONE
        : AssigneeId is not null ? FeedTaskState.PICKED_UP
        : FeedTaskState.OPEN;

    /// <summary>The facts <see cref="TaskClaimRule"/> judges - the same rule the claim write enforces.</summary>
    public TaskClaimFacts ClaimFacts => new(AssigneeId, Status, EscrowStatus, HasAgreement, EquityReward);
}

/// <summary>The state chip a HELP_WANTED card shows: Open / Picked up by X / Done.</summary>
public enum FeedTaskState
{
    OPEN,
    PICKED_UP,
    DONE,
}

/// <summary>One post's stored score and the signals it is recomputed from.</summary>
public sealed record FeedQualityRow(string PostId, decimal StoredQuality, FeedQualitySignals Signals);

/// <summary>Which slice of the feed a page reads: home, one project, one guild, or one tag.</summary>
public sealed record FeedScope(FeedScopeKind Kind, string? Id)
{
    public static FeedScope Home { get; } = new(FeedScopeKind.Home, null);

    /// <summary>One project or guild is one subject, read newest first; home and a tag are ranked.</summary>
    public FeedPagingMode Mode => Kind is FeedScopeKind.Project or FeedScopeKind.Guild
        ? FeedPagingMode.Recency
        : FeedPagingMode.Ranked;

    /// <summary>The canonical text form, which a cursor is bound to.</summary>
    public string Key => Kind switch
    {
        FeedScopeKind.Project => "project:" + Id,
        FeedScopeKind.Guild => "guild:" + Id,
        FeedScopeKind.Tag => "tag:" + Id,
        _ => "home",
    };

    /// <summary>"home" (or nothing), "project:{id}", "guild:{id}" or "tag:{tag}" - the tag normalised like a stored one.</summary>
    public static bool TryParse(string? text, out FeedScope scope)
    {
        scope = Home;
        if (string.IsNullOrWhiteSpace(text) || text.Trim() == "home")
            return true;

        var separator = text.IndexOf(':');
        if (separator <= 0 || separator == text.Length - 1)
            return false;

        var kind = text[..separator].Trim();
        var id = text[(separator + 1)..].Trim();
        if (id.Length is 0 or > 64)
            return false;

        switch (kind)
        {
            case "project":
                scope = new FeedScope(FeedScopeKind.Project, id);
                return true;
            case "guild":
                scope = new FeedScope(FeedScopeKind.Guild, id);
                return true;
            case "tag" when Hashtags.Normalize(id) is { } tag:
                scope = new FeedScope(FeedScopeKind.Tag, tag);
                return true;
            default:
                return false;
        }
    }
}

/// <summary>A server-side cut of the feed, composed under the read gate: only ever narrows what the viewer may see.</summary>
public enum FeedView
{
    /// <summary>No cut.</summary>
    All,

    /// <summary>Raised items on things the viewer owns, is assigned to or belongs to, plus their unfinished assigned tasks.</summary>
    NeedsYou,

    /// <summary>Cards on projects or guilds they follow or belong to, or by people they follow.</summary>
    Following,

    /// <summary>Cards the viewer wrote, or about objects they own (or their own member card).</summary>
    Mine,
}

/// <summary>The request's view and subject-kind filter; its <see cref="Key"/> is bound into the cursor.</summary>
/// <param name="Kinds">Distinct, sorted. Empty = every kind (also when every kind is listed).</param>
public sealed record FeedFilter(FeedView View, IReadOnlyList<FeedSubjectKind> Kinds)
{
    public static FeedFilter None { get; } = new(FeedView.All, []);

    public bool IsNone => View == FeedView.All && Kinds.Count == 0;

    /// <summary>"all" | "needs-you" | "following" | "mine"; an unknown value reads as all (a stale client, not an error).</summary>
    public static FeedFilter Parse(string? view, string? kinds)
    {
        var parsedView = view?.Trim().ToLowerInvariant() switch
        {
            "needs-you" => FeedView.NeedsYou,
            "following" => FeedView.Following,
            "mine" => FeedView.Mine,
            _ => FeedView.All,
        };

        // Unknown names are ignored, not errors; a list that names every kind filters nothing.
        var parsedKinds = (kinds ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(name => Enum.TryParse<FeedSubjectKind>(name, ignoreCase: true, out var kind) && Enum.IsDefined(kind) ? (FeedSubjectKind?)kind : null)
            .OfType<FeedSubjectKind>()
            .Distinct()
            .Order()
            .ToList();
        if (parsedKinds.Count == Enum.GetValues<FeedSubjectKind>().Length)
            parsedKinds.Clear();
        return new FeedFilter(parsedView, parsedKinds);
    }

    /// <summary>Empty for no filter; else "needs-you;PROJECT,TASK". Appended to the scope key a cursor is bound to.</summary>
    public string Key => IsNone
        ? string.Empty
        : View switch
        {
            FeedView.NeedsYou => "needs-you",
            FeedView.Following => "following",
            FeedView.Mine => "mine",
            _ => "all",
        } + (Kinds.Count == 0 ? string.Empty : ";" + string.Join(',', Kinds));
}

public enum FeedScopeKind
{
    Home,
    Project,
    Guild,
    Tag,
}

/// <summary>Renders a reason as the sentence a card shows, with live names; see Feed/AGENTS.md §Reasons.</summary>
public static class FeedReasonText
{
    public static string Render(
        FeedReason reason,
        FeedNames names,
        IReadOnlyDictionary<string, string> sectorLabels)
    {
        var about = reason.AboutId;
        string Project() => about is not null && names.Projects.TryGetValue(about, out var project) ? project.Title : "a project";
        string Guild() => about is not null && names.Guilds.TryGetValue(about, out var guild) ? guild.Name : "a guild";
        string Person() => about is not null && names.People.TryGetValue(about, out var person) && person.Name is { Length: > 0 } name
            ? name
            : "someone";
        string Sector() => about is not null && sectorLabels.TryGetValue(about, out var label) ? label : Humanize(about);
        string Tag() => "#" + about;

        return reason.Kind switch
        {
            FeedReasonKind.FollowedProject => $"Because you follow {Project()}",
            FeedReasonKind.ProjectTeam => $"Because you're on the {Project()} team",
            FeedReasonKind.FollowedGuild => $"Because you follow {Guild()}",
            FeedReasonKind.GuildMember => $"Because you're in {Guild()}",
            FeedReasonKind.FollowedPerson => $"Because you follow {Person()}",
            FeedReasonKind.YourActivity => "Your activity",
            FeedReasonKind.TagInterest => $"Because you're into {Tag()}",
            FeedReasonKind.YourSector => $"In {Sector()}, one of your sectors",
            FeedReasonKind.NewInSector => $"New in {Sector()}",
            FeedReasonKind.NewProject => "New on ArdaNova",
            FeedReasonKind.Discovery => reason.About switch
            {
                FeedReasonSubject.Sector => $"Discovery: {Sector()}",
                FeedReasonSubject.Tag => $"Discovery: {Tag()}",
                _ => "Discovery: something you don't follow yet",
            },
            FeedReasonKind.StateChanged => "Now " + Humanize(about).ToLowerInvariant(),
            FeedReasonKind.InScope => reason.About switch
            {
                FeedReasonSubject.Project => $"From {Project()}",
                FeedReasonSubject.Guild => $"From {Guild()}",
                FeedReasonSubject.Tag => $"Tagged {Tag()}",
                FeedReasonSubject.Sector => $"In {Sector()}",
                _ => "On ArdaNova",
            },
            _ => "On ArdaNova",
        };
    }

    /// <summary>A sector or state code made readable: CARE_SERVICES -> "Care services", IN_REVIEW -> "In review".</summary>
    public static string Humanize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return "a sector";
        var words = code.Replace('_', ' ').ToLowerInvariant();
        return char.ToUpperInvariant(words[0]) + words[1..];
    }
}
