namespace ArdaNova.Application.Feed;

using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Application.DTOs;
using ArdaNova.Application.Services.Implementations;
using ArdaNova.Application.Services.Interfaces;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// The one write path of the unified feed: a note, or an object's single card plus the author's words as activity.
/// Rules and the reasons behind them: Feed/AGENTS.md §S3 publish.
/// </summary>
public sealed class FeedPublishService : IFeedPublishService
{
    public const string SharedKind = "SHARED";
    public const string IntroducedKind = "INTRODUCED";

    /// <summary>The longest words an author may attach to an object's card (a note keeps PostService's own rules).</summary>
    public const int MaxActivityTextLength = 2000;

    public const string NotEligibleMessage = "That cannot be shared to the feed right now.";
    public const string ModeratedMessage = "A moderator removed this card.";
    public const string DefaultAskText = "Could use a hand on this task.";
    /// <summary>The state a SHARED activity carries once its author withdrew the words.</summary>
    public const string WordsWithdrawnState = "WORDS_WITHDRAWN";
    /// <summary>The audit row each publish that changed something writes; the hourly limit counts these, so deleting a post cannot refund one.</summary>
    public const string PublishAuditEntity = "FeedPublish";
    /// <summary>The longest note (the composer implies none, so the server owns the cap; PostService.MaxContentLength).</summary>
    public const int MaxNoteLength = PostService.MaxContentLength;
    public const string AskOnADoneTask = "This task is done.";
    public const string AskOnlyOnATask = "Only a task can ask for help.";
    public const string NotAMember = "Only its creator or a member of its project or guild can share this.";

    private static readonly TimeSpan RateWindow = TimeSpan.FromHours(1);
    private const string UniqueViolationSqlState = "23505";

    private readonly IRepository<Post> _posts;
    private readonly IRepository<FeedActivity> _activities;
    private readonly IRepository<Project> _projects;
    private readonly IRepository<ProjectTask> _tasks;
    private readonly IRepository<Event> _events;
    private readonly IRepository<Guild> _guilds;
    private readonly IRepository<Proposal> _proposals;
    private readonly IRepository<Product> _products;
    private readonly IRepository<User> _users;
    private readonly IRepository<Activity> _audit;
    private readonly IOpportunityService _opportunities;
    private readonly IHierarchyAuthorizationService _authorization;
    private readonly IPostService _postService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IFeedPublishLock _lock;
    private readonly FeedPublishOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<FeedPublishService> _logger;

    public FeedPublishService(
        IRepository<Post> posts,
        IRepository<FeedActivity> activities,
        IRepository<Project> projects,
        IRepository<ProjectTask> tasks,
        IRepository<Event> events,
        IRepository<Guild> guilds,
        IRepository<Proposal> proposals,
        IRepository<Product> products,
        IRepository<User> users,
        IRepository<Activity> audit,
        IOpportunityService opportunities,
        IHierarchyAuthorizationService authorization,
        IPostService postService,
        IUnitOfWork unitOfWork,
        IFeedPublishLock publishLock,
        FeedPublishOptions options,
        TimeProvider clock,
        ILogger<FeedPublishService> logger)
    {
        _posts = posts;
        _activities = activities;
        _projects = projects;
        _tasks = tasks;
        _events = events;
        _guilds = guilds;
        _proposals = proposals;
        _products = products;
        _users = users;
        _audit = audit;
        _opportunities = opportunities;
        _authorization = authorization;
        _postService = postService;
        _unitOfWork = unitOfWork;
        _lock = publishLock;
        _options = options;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>What a kind's object looks like to the publisher: where its card points and who may see it.</summary>
    /// <param name="ForNewCard">The audience a NEW card would have (the projector's Enter rule); null = not eligible.</param>
    /// <param name="ForExistingCard">The audience a stored card may keep or regain (the Retain rule); null = not eligible.</param>
    private sealed record Subject(
        string Title,
        FeedEnvelopeTargets Targets,
        PostVisibility? ForNewCard,
        PostVisibility? ForExistingCard,
        bool MayPost,
        bool TaskIsDone = false);

    /// <summary>An object resolved for this caller, or the refusal that answers instead.</summary>
    private readonly record struct Resolution(Subject? Subject, FeedPublishResult? Refusal)
    {
        public static Resolution Found(Subject subject) => new(subject, null);

        public static Resolution Hidden() => new(null, FeedPublishResult.Fail(FeedPublishStatus.NotFound, "Not found"));
    }

    /// <summary>The service's one clock (TimeProvider), truncated to the millisecond the database keeps.</summary>
    private DateTime Now()
    {
        var moment = _clock.GetUtcNow().UtcDateTime;
        return new DateTime(moment.Ticks - moment.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
    }

    public async Task<FeedPublishResult> PublishAsync(string authorId, FeedPublishRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(authorId))
            return FeedPublishResult.Fail(FeedPublishStatus.Unauthorized, "A signed-in author is required");

        var content = FeedText.StripControl(request.Content).Trim();
        content = content.Length == 0 ? null : content;
        request = request with { SubjectId = request.SubjectId is null ? null : FeedText.StripControl(request.SubjectId).Trim() };
        var invalid = Validate(request, content, authorId);
        if (invalid is not null)
            return FeedPublishResult.Fail(FeedPublishStatus.Invalid, invalid);

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            // Author first, subject second, always: one order means two publishers can never wait on each other.
            await _lock.AcquireAsync($"feed-publish-author:{authorId}", ct);
            var result = request.SubjectKind switch
            {
                FeedSubjectKind.NOTE => await PublishNoteAsync(authorId, request, content!, ct),
                FeedSubjectKind.MEMBER => await PublishIntroductionAsync(authorId, request, content!, ct),
                _ => await PublishObjectAsync(authorId, request, content, ct),
            };

            if (result.IsSuccess)
                await _unitOfWork.CommitTransactionAsync(ct);
            else
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            return result;
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            _unitOfWork.ClearTrackedChanges();
            throw;
        }
    }

    private static string? Validate(FeedPublishRequest request, string? content, string authorId)
    {
        if (request.Media is { Count: > 0 } && request.SubjectKind != FeedSubjectKind.NOTE)
            return "Only a note carries images";
        if (FeedPostMedia.Validate(request.Media, authorId) is { } badMedia)
            return badMedia;

        if (!Enum.IsDefined(request.SubjectKind))
            return "Unknown subject kind";
        if (request.Visibility is { } visibility && !Enum.IsDefined(visibility))
            return "Unknown visibility";
        if (content is not null && request.SubjectKind == FeedSubjectKind.NOTE && content.Length > MaxNoteLength)
            return $"A field note is limited to {MaxNoteLength} characters";
        if (content is not null && request.SubjectKind != FeedSubjectKind.NOTE && content.Length > MaxActivityTextLength)
            return $"Words on a shared card are limited to {MaxActivityTextLength} characters";

        switch (request.SubjectKind)
        {
            case FeedSubjectKind.NOTE:
                if (content is null)
                    return "A field note needs something to say";
                if (!string.IsNullOrWhiteSpace(request.SubjectId))
                    return "A note has no subject";
                if (request.Ask == true)
                    return FeedPublishService.AskOnlyOnATask;
                return null;
            case FeedSubjectKind.MEMBER:
                if (content is null)
                    return "An introduction needs something to say";
                if (request.Ask == true)
                    return FeedPublishService.AskOnlyOnATask;
                return null;
            default:
                if (string.IsNullOrWhiteSpace(request.SubjectId))
                    return "A subject id is required";
                if (!FeedText.IsId(request.SubjectId))
                    return "A subject id is malformed";
                if (request.Ask == true && request.SubjectKind != FeedSubjectKind.TASK)
                    return FeedPublishService.AskOnlyOnATask;
                if (!string.IsNullOrWhiteSpace(request.ProjectId) || !string.IsNullOrWhiteSpace(request.GuildId))
                    return "Only a note is attached to a project or guild";
                return null;
        }
    }

    // ---- NOTE -------------------------------------------------------------------------------

    /// <summary>A new written post each time, through PostService.CreateAsync so old and new clients share one writer.</summary>
    private async Task<FeedPublishResult> PublishNoteAsync(
        string authorId, FeedPublishRequest request, string content, CancellationToken ct)
    {
        // Today's attachment rule (PostsController.ActorMayPostToAsync): only a member adds to a project's or group's record.
        if (!string.IsNullOrWhiteSpace(request.ProjectId)
            && !await _authorization.IsProjectMemberAsync(authorId, request.ProjectId, ct))
            return FeedPublishResult.Fail(FeedPublishStatus.Forbidden, NotAMember);
        if (!string.IsNullOrWhiteSpace(request.GuildId) && !await IsGuildMemberAsync(authorId, request.GuildId, ct))
            return FeedPublishResult.Fail(FeedPublishStatus.Forbidden, NotAMember);

        var limited = await RateLimitAsync(authorId, ct);
        if (limited is not null)
            return limited;

        var created = await _postService.CreateAsync(new CreatePostDto
        {
            AuthorId = authorId,
            ProjectId = request.ProjectId,
            GuildId = request.GuildId,
            Type = PostType.POST,
            Visibility = request.Visibility ?? PostVisibility.PUBLIC,
            Content = content,
            Metadata = FeedPostMedia.ToMetadata(request.Media),
        }, ct);
        if (!created.IsSuccess)
            return FeedPublishResult.Fail(FeedPublishStatus.Invalid, created.Error ?? "The note was refused");

        var post = created.Value!;
        await RecordPublishAsync(authorId, post.Id, "NOTE", Now(), ct);
        await _unitOfWork.SaveChangesAsync(ct);
        return FeedPublishResult.Success(new FeedPublishResponse(
            post.Id, nameof(FeedPublishOutcome.Created), nameof(FeedSubjectKind.NOTE), null, post.Visibility.ToString()));
    }

    // ---- MEMBER -----------------------------------------------------------------------------

    /// <summary>The caller's own introduction on their own member card: at most one, a second call edits it.</summary>
    private async Task<FeedPublishResult> PublishIntroductionAsync(
        string authorId, FeedPublishRequest request, string content, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(request.SubjectId)
            && !string.Equals(request.SubjectId, authorId, StringComparison.Ordinal))
            return FeedPublishResult.Fail(FeedPublishStatus.Forbidden, "Only you can introduce yourself");

        var user = await _users.Query().Where(candidate => candidate.id == authorId)
            .Select(candidate => new MemberSource(
                candidate.id, candidate.name, candidate.image, candidate.bio, candidate.emailVerified,
                candidate.createdAt, candidate.updatedAt))
            .FirstOrDefaultAsync(ct);
        if (user is null)
            return FeedPublishResult.Fail(FeedPublishStatus.NotFound, "Not found");
        // The projector's own rule: a verified email and a display name, or there is no member card to attach to.
        var member = FeedProjectionRules.Evaluate(user);
        if (member.Entry is null)
            return FeedPublishResult.Fail(FeedPublishStatus.NotEligible, NotEligibleMessage);

        var limited = await RateLimitAsync(authorId, ct);
        if (limited is not null)
            return limited;

        await _lock.AcquireSubjectAsync(new FeedSubjectRef(FeedSubjectKind.MEMBER, authorId), ct);
        var now = Now();
        var card = await FindCardAsync(FeedSubjectKind.MEMBER, authorId, ct);
        var outcome = FeedPublishOutcome.Updated;
        if (card is null)
        {
            // Only public profile fields (name, avatar, headline) are ever drawn from a member card; the audience is
            // the widest the post model can express because it has no "signed-in members" value (see AGENTS.md).
            card = FeedProjectionRules.ToPost(member.Entry, now);
            await _posts.AddAsync(card, ct);
            outcome = FeedPublishOutcome.Created;
        }
        else if (card.retractedAt is not null)
        {
            if (await IsModeratedAsync(card.id, ct))
                return FeedPublishResult.Fail(FeedPublishStatus.NotEligible, ModeratedMessage);
            card.retractedAt = null;
            card.visibility = member.Retained ?? FeedProjectionRules.MemberCardAudience;
            outcome = FeedPublishOutcome.Restored;
        }

        var key = $"introduced:{authorId}";
        var introduction = await _activities.Query().FirstOrDefaultAsync(activity => activity.sourceKey == key, ct);
        if (introduction is null)
        {
            await AddActivityAsync(card, IntroducedKind, content, authorId, key, now, ct);
            Advance(card, now);
        }
        else if (!string.Equals(FeedActivityText.Of(introduction.kind, introduction.text, introduction.state), content, StringComparison.Ordinal))
        {
            introduction.text = content;
            introduction.state = null;
            introduction.occurredAt = now;
            card.updatedAt = now;
            BumpWhenCooledDown(card, now);
        }
        else if (outcome == FeedPublishOutcome.Updated)
        {
            outcome = FeedPublishOutcome.Unchanged;
        }

        if (outcome != FeedPublishOutcome.Unchanged)
            await RecordPublishAsync(authorId, authorId, "MEMBER", now, ct);
        await _unitOfWork.SaveChangesAsync(ct);
        return Respond(card, outcome);
    }

    // ---- Objects ----------------------------------------------------------------------------

    private async Task<FeedPublishResult> PublishObjectAsync(
        string authorId, FeedPublishRequest request, string? content, CancellationToken ct)
    {
        var kind = request.SubjectKind;
        var subjectId = request.SubjectId!.Trim();

        // 404 before 403: an object the caller cannot see answers exactly like a missing one.
        var resolution = await ResolveAsync(kind, subjectId, authorId, ct);
        if (resolution.Refusal is not null)
            return resolution.Refusal;
        var subject = resolution.Subject!;
        if (!subject.MayPost)
            return FeedPublishResult.Fail(FeedPublishStatus.Forbidden, NotAMember);
        if (request.Ask == true && subject.TaskIsDone)
            return FeedPublishResult.Fail(FeedPublishStatus.NotEligible, AskOnADoneTask);

        var limited = await RateLimitAsync(authorId, ct);
        if (limited is not null)
            return limited;

        // One card per object, held under a lock keyed on the subject (the unique index ships after the backfill).
        await _lock.AcquireSubjectAsync(new FeedSubjectRef(kind, subjectId), ct);
        var now = Now();
        var card = await FindCardAsync(kind, subjectId, ct);
        var outcome = FeedPublishOutcome.Updated;
        if (card is null)
        {
            if (subject.ForNewCard is not { } audience)
                return FeedPublishResult.Fail(FeedPublishStatus.NotEligible, NotEligibleMessage);

            // The audience is the object's (Scoped for a private project); the request's visibility is a NOTE's alone.
            card = NewCard(authorId, kind, subjectId, subject.Title, audience, subject.Targets, now);
            await _posts.AddAsync(card, ct);
            outcome = FeedPublishOutcome.Created;
        }
        else
        {
            if (subject.ForExistingCard is not { } kept)
                return FeedPublishResult.Fail(FeedPublishStatus.NotEligible, NotEligibleMessage);

            if (card.retractedAt is not null)
            {
                if (await IsModeratedAsync(card.id, ct))
                    return FeedPublishResult.Fail(FeedPublishStatus.NotEligible, ModeratedMessage);
                card.retractedAt = null;
                card.visibility = kept;
                outcome = FeedPublishOutcome.Restored;
            }
            else if (card.visibility == PostVisibility.PUBLIC && kept != PostVisibility.PUBLIC)
            {
                // The object narrowed since the card was drawn; the card never stays wider than its object.
                card.visibility = kept;
            }
        }

        var wrote = outcome != FeedPublishOutcome.Updated;
        // An ask carries its words on the HELP_REQUESTED activity (and the ask post); every other share is a SHARED activity.
        if (content is not null && request.Ask != true && !await RepeatedWithinCooldownAsync(card, authorId, content, now, ct))
        {
            await AddActivityAsync(card, SharedKind, content, authorId, SharedKey(kind, subjectId, authorId, content, now), now, ct);
            Advance(card, now);
            wrote = true;
        }

        if (request.Ask == true)
        {
            var (marked, refusal) = await MarkAskAsync(card, subjectId, authorId, content, now, ct);
            if (refusal is not null)
                return refusal;
            wrote |= marked;
        }

        if (!wrote)
            outcome = FeedPublishOutcome.Unchanged;
        else
            await RecordPublishAsync(authorId, subjectId, kind.ToString(), now, ct);

        try
        {
            await _unitOfWork.SaveChangesAsync(ct);
        }
        catch (DbUpdateException failure) when (failure.InnerException is DbException { SqlState: UniqueViolationSqlState })
        {
            // The sourceKey already stands: an identical repeat from another instance is the same no-op.
            _unitOfWork.ClearTrackedChanges();
            return FeedPublishResult.Success(new FeedPublishResponse(
                card.id, nameof(FeedPublishOutcome.Unchanged), kind.ToString(), subjectId, card.visibility.ToString()));
        }

        return Respond(card, outcome);
    }

    /// <summary>The object as this caller sees it; every kind answers from that object's own visibility rule.</summary>
    private async Task<Resolution> ResolveAsync(FeedSubjectKind kind, string id, string authorId, CancellationToken ct)
    {
        var viewer = new ProjectViewer(authorId, IsAdmin: false);
        return await ResolveKindAsync(kind, id, authorId, viewer, ct);
    }

    /// <summary>A project is public once it has been published and is out of DRAFT.</summary>
    private async Task<bool> ProjectIsPublicAsync(string projectId, CancellationToken ct)
        => await _projects.Query().AnyAsync(project => project.id == projectId
            && project.status != ProjectStatus.DRAFT && project.publishedAt != null, ct);

    private async Task<Resolution> ResolveKindAsync(
        FeedSubjectKind kind, string id, string authorId, ProjectViewer viewer, CancellationToken ct)
    {
        return kind switch
        {
            FeedSubjectKind.PROJECT => await ResolveProjectAsync(id, authorId, viewer, ct),
            FeedSubjectKind.TASK => await ResolveTaskAsync(id, authorId, viewer, ct),
            FeedSubjectKind.OPPORTUNITY => await ResolveOpportunityAsync(id, authorId, viewer, ct),
            FeedSubjectKind.EVENT => await ResolveEventAsync(id, authorId, viewer, ct),
            FeedSubjectKind.GUILD => await ResolveGuildAsync(id, authorId, ct),
            FeedSubjectKind.PROPOSAL => await ResolveProposalAsync(id, authorId, viewer, ct),
            FeedSubjectKind.PRODUCT => await ResolveProductAsync(id, authorId, viewer, ct),
            _ => Resolution.Hidden(),
        };
    }

    /// <summary>Seen: not a DRAFT, or yours (ProjectQueryFilters.VisibleTo). May post: creator or member. Card: the launch rule.</summary>
    private async Task<Resolution> ResolveProjectAsync(string id, string authorId, ProjectViewer viewer, CancellationToken ct)
    {
        var project = await _projects.Query()
            .Where(ProjectQueryFilters.VisibleTo(viewer))
            .Where(candidate => candidate.id == id)
            .Select(candidate => new { candidate.id, candidate.title, candidate.createdById, candidate.publishedAt })
            .FirstOrDefaultAsync(ct);
        if (project is null)
            return Resolution.Hidden();

        var source = new ProjectLaunchSource(project.id, project.title, project.createdById, project.publishedAt);
        return Resolution.Found(new Subject(
            project.title,
            FeedProjectionRules.TargetsOf(source),
            FeedProjectionRules.Enter(source)?.Visibility,
            FeedProjectionRules.Retain(source),
            await _authorization.IsProjectMemberAsync(authorId, project.id, ct)));
    }

    /// <summary>Seen: its project is (TasksController.ProjectNotVisibleAsync). May post: member of that project. Card: once the project is out of DRAFT.</summary>
    private async Task<Resolution> ResolveTaskAsync(string id, string authorId, ProjectViewer viewer, CancellationToken ct)
    {
        var task = await _tasks.Query().Where(candidate => candidate.id == id)
            .Select(candidate => new { candidate.id, candidate.projectId, candidate.title, candidate.status })
            .FirstOrDefaultAsync(ct);
        if (task is null)
            return Resolution.Hidden();

        var project = await _projects.Query()
            .Where(ProjectQueryFilters.VisibleTo(viewer))
            .Where(candidate => candidate.id == task.projectId)
            .Select(candidate => new { candidate.id })
            .FirstOrDefaultAsync(ct);
        if (project is null)
            return Resolution.Hidden();

        // The projector's rule (FeedProjectionRules.Scoped): PUBLIC while the project is published, the team's until then.
        var audience = FeedProjectionRules.Scoped(PostVisibility.PUBLIC, task.projectId, await ProjectIsPublicAsync(task.projectId, ct));
        return Resolution.Found(new Subject(
            task.title,
            new FeedEnvelopeTargets(ProjectId: task.projectId),
            audience,
            audience,
            await _authorization.IsProjectMemberAsync(authorId, task.projectId, ct),
            TaskIsDone: task.status == ArdaNova.Domain.Models.Enums.TaskStatus.COMPLETED));
    }

    /// <summary>Seen: OpportunityService's own VisibleOpportunities rule. May post: poster, or member of its project or guild.</summary>
    private async Task<Resolution> ResolveOpportunityAsync(string id, string authorId, ProjectViewer viewer, CancellationToken ct)
    {
        var read = await _opportunities.GetVisibleByIdAsync(viewer, id, ct);
        if (!read.IsSuccess)
            return Resolution.Hidden();

        var opportunity = read.Value!;
        var source = new OpportunitySource(
            opportunity.Id, opportunity.Title, opportunity.PosterId, opportunity.Status,
            opportunity.ProjectId, opportunity.GuildId, opportunity.UpdatedAt,
            ProjectPublished: opportunity.ProjectId is null || await ProjectIsPublicAsync(opportunity.ProjectId, ct));
        var mayPost = string.Equals(opportunity.PosterId, authorId, StringComparison.Ordinal)
            || (opportunity.ProjectId is not null
                && await _authorization.IsProjectMemberAsync(authorId, opportunity.ProjectId, ct))
            || (opportunity.GuildId is not null && await IsGuildMemberAsync(authorId, opportunity.GuildId, ct));
        return Resolution.Found(new Subject(
            opportunity.Title,
            FeedProjectionRules.TargetsOf(source),
            FeedProjectionRules.Enter(source)?.Visibility,
            FeedProjectionRules.Retain(source),
            mayPost));
    }

    /// <summary>
    /// Seen: the event's own audience (the projector's EventAudience), through a visible project; the organizer always.
    /// May post: organizer, or member of its project or guild.
    /// </summary>
    private async Task<Resolution> ResolveEventAsync(string id, string authorId, ProjectViewer viewer, CancellationToken ct)
    {
        var evt = await _events.Query().Where(candidate => candidate.id == id).FirstOrDefaultAsync(ct);
        if (evt is null)
            return Resolution.Hidden();

        var organizer = string.Equals(evt.organizerId, authorId, StringComparison.Ordinal);
        var projectMember = evt.projectId is not null
            && await _authorization.IsProjectMemberAsync(authorId, evt.projectId, ct);
        var guildMember = evt.guildId is not null && await IsGuildMemberAsync(authorId, evt.guildId, ct);
        var projectVisible = evt.projectId is null
            || await _projects.Query().Where(ProjectQueryFilters.VisibleTo(viewer))
                .AnyAsync(candidate => candidate.id == evt.projectId, ct);
        var seen = projectVisible && (organizer || evt.visibility switch
        {
            EventVisibility.PUBLIC => evt.status != EventStatus.DRAFT,
            EventVisibility.PROJECT_MEMBERS => projectMember,
            EventVisibility.GUILD_MEMBERS => guildMember,
            _ => false,
        });
        if (!seen)
            return Resolution.Hidden();

        var source = new EventSource(
            evt.id, evt.title, evt.organizerId, evt.status, evt.visibility,
            evt.projectId, evt.guildId, evt.startDate, evt.updatedAt,
            ProjectPublished: evt.projectId is null || await ProjectIsPublicAsync(evt.projectId, ct));
        return Resolution.Found(new Subject(
            evt.title,
            FeedProjectionRules.TargetsOf(source),
            FeedProjectionRules.Enter(source)?.Visibility,
            FeedProjectionRules.Retain(source),
            organizer || projectMember || guildMember));
    }

    /// <summary>Seen: by everyone (GuildsController.GetById has no gate). May post: its owner or a member.</summary>
    private async Task<Resolution> ResolveGuildAsync(string id, string authorId, CancellationToken ct)
    {
        var guild = await _guilds.Query().Where(candidate => candidate.id == id)
            .Select(candidate => new { candidate.id, candidate.name, candidate.ownerId, candidate.createdAt })
            .FirstOrDefaultAsync(ct);
        if (guild is null)
            return Resolution.Hidden();

        var source = new GuildFoundedSource(guild.id, guild.name, guild.ownerId, guild.createdAt);
        return Resolution.Found(new Subject(
            guild.name,
            FeedProjectionRules.TargetsOf(source),
            FeedProjectionRules.Enter(source)?.Visibility,
            FeedProjectionRules.Retain(source),
            await IsGuildMemberAsync(authorId, guild.id, ct)));
    }

    /// <summary>
    /// Seen: GovernanceService.VisibleProposals - a visible project, and a DRAFT only to its creator and the project's
    /// managers (re-stated here because the service's own read resolves due votes, a write). May post: creator or
    /// project member. Card: any proposal that is not a DRAFT or CANCELLED.
    /// </summary>
    private async Task<Resolution> ResolveProposalAsync(string id, string authorId, ProjectViewer viewer, CancellationToken ct)
    {
        var visibleProjectIds = _projects.Query().Where(ProjectQueryFilters.VisibleTo(viewer)).Select(project => project.id);
        var managedProjectIds = _projects.Query()
            .Where(project => project.createdById == authorId
                || project.ProjectMembers.Any(member => member.userId == authorId
                    && (member.role == ProjectRole.FOUNDER
                        || member.role == ProjectRole.LEADER
                        || member.role == ProjectRole.CORE_CONTRIBUTOR)))
            .Select(project => project.id);
        var proposal = await _proposals.Query()
            .Where(candidate => candidate.id == id
                && visibleProjectIds.Contains(candidate.projectId)
                && (candidate.status != ProposalStatus.DRAFT
                    || candidate.creatorId == authorId
                    || managedProjectIds.Contains(candidate.projectId)))
            .Select(candidate => new { candidate.id, candidate.title, candidate.projectId, candidate.creatorId, candidate.status })
            .FirstOrDefaultAsync(ct);
        if (proposal is null)
            return Resolution.Hidden();

        var audience = proposal.status is ProposalStatus.DRAFT or ProposalStatus.CANCELLED
            ? (PostVisibility?)null
            : FeedProjectionRules.Scoped(PostVisibility.PUBLIC, proposal.projectId, await ProjectIsPublicAsync(proposal.projectId, ct));
        return Resolution.Found(new Subject(
            proposal.title,
            new FeedEnvelopeTargets(ProjectId: proposal.projectId),
            audience,
            audience,
            string.Equals(proposal.creatorId, authorId, StringComparison.Ordinal)
                || await _authorization.IsProjectMemberAsync(authorId, proposal.projectId, ct)));
    }

    /// <summary>
    /// Seen: ProductsController has no gate at all, so this takes the stricter rule: a visible project, and an inactive
    /// product only to its owner and the project's members. May post: the product's owner or a project member.
    /// </summary>
    private async Task<Resolution> ResolveProductAsync(string id, string authorId, ProjectViewer viewer, CancellationToken ct)
    {
        var product = await _products.Query().Where(candidate => candidate.id == id)
            .Select(candidate => new { candidate.id, candidate.name, candidate.projectId, candidate.userId, candidate.isActive })
            .FirstOrDefaultAsync(ct);
        if (product is null)
            return Resolution.Hidden();

        var projectVisible = await _projects.Query().Where(ProjectQueryFilters.VisibleTo(viewer))
            .AnyAsync(candidate => candidate.id == product.projectId, ct);
        if (!projectVisible)
            return Resolution.Hidden();

        var mayPost = string.Equals(product.userId, authorId, StringComparison.Ordinal)
            || await _authorization.IsProjectMemberAsync(authorId, product.projectId, ct);
        if (!product.isActive && !mayPost)
            return Resolution.Hidden();

        var audience = product.isActive
            ? FeedProjectionRules.Scoped(PostVisibility.PUBLIC, product.projectId, await ProjectIsPublicAsync(product.projectId, ct))
            : (PostVisibility?)null;
        return Resolution.Found(new Subject(
            product.name, new FeedEnvelopeTargets(ProjectId: product.projectId), audience, audience, mayPost));
    }

    // ---- Cards ------------------------------------------------------------------------------

    /// <summary>
    /// The object's canonical card: the OLDEST card stamped with the subject (the backfill keeps the oldest too), else a
    /// legacy envelope of that object, adopted by stamping the subject on it. Duplicates are tolerated, never created.
    /// </summary>
    private async Task<Post?> FindCardAsync(FeedSubjectKind kind, string subjectId, CancellationToken ct)
    {
        var stamped = await _posts.Query()
            .Where(post => post.subjectKind == kind && post.subjectId == subjectId)
            .OrderBy(post => post.createdAt).ThenBy(post => post.id)
            .FirstOrDefaultAsync(ct);
        if (stamped is not null)
            return stamped;

        if (LegacySourceOf(kind) is not { } sourceType)
            return null;

        var legacy = await _posts.Query()
            .Where(post => post.sourceType == sourceType && post.sourceId == subjectId)
            .FirstOrDefaultAsync(ct);
        if (legacy is null)
            return null;

        legacy.subjectKind = kind;
        legacy.subjectId = subjectId;
        legacy.lastActivityAt ??= legacy.createdAt;
        return legacy;
    }

    /// <summary>The projector's envelope for an object, which is that object's card until the backfill stamps it.</summary>
    private static FeedSourceType? LegacySourceOf(FeedSubjectKind kind) => kind switch
    {
        FeedSubjectKind.PROJECT => FeedSourceType.PROJECT,
        FeedSubjectKind.TASK => FeedSourceType.PROJECT_TASK,
        FeedSubjectKind.OPPORTUNITY => FeedSourceType.OPPORTUNITY,
        FeedSubjectKind.EVENT => FeedSourceType.EVENT,
        FeedSubjectKind.GUILD => FeedSourceType.GUILD,
        _ => null,
    };

    private static Post NewCard(
        string authorId,
        FeedSubjectKind kind,
        string subjectId,
        string? title,
        PostVisibility audience,
        FeedEnvelopeTargets targets,
        DateTime now) => new()
    {
        id = Guid.NewGuid().ToString(),
        authorId = authorId,
        projectId = targets.ProjectId,
        guildId = targets.GuildId,
        opportunityId = targets.OpportunityId,
        eventId = targets.EventId,
        type = PostType.POST,
        visibility = audience,
        title = title,
        content = string.Empty,
        hashtags = Hashtags.Extract(title),
        subjectKind = kind,
        subjectId = subjectId,
        lastActivityAt = now,
        activityCount = 0,
        createdAt = now,
        updatedAt = now,
    };

    private static FeedPublishResult Respond(Post card, FeedPublishOutcome outcome)
        => FeedPublishResult.Success(new FeedPublishResponse(
            card.id, outcome.ToString(), (card.subjectKind ?? FeedSubjectKind.NOTE).ToString(), card.subjectId, card.visibility.ToString()));

    /// <summary>True while the card's latest MODERATED has no later MODERATION_LIFTED (the projector's own rule, FeedModeration).</summary>
    private async Task<bool> IsModeratedAsync(string cardId, CancellationToken ct)
    {
        var moderated = await _activities.Query()
            .Where(activity => activity.postId == cardId && activity.kind == FeedActivityKinds.Moderated)
            .MaxAsync(activity => (DateTime?)activity.occurredAt, ct);
        var lifted = await _activities.Query()
            .Where(activity => activity.postId == cardId && activity.kind == FeedActivityKinds.ModerationLifted)
            .MaxAsync(activity => (DateTime?)activity.occurredAt, ct);
        return FeedModeration.IsModerated(moderated, lifted);
    }

    private async Task<bool> IsGuildMemberAsync(string userId, string guildId, CancellationToken ct)
        => await _guilds.Query().AnyAsync(guild => guild.id == guildId
            && (guild.ownerId == userId || guild.GuildMembers.Any(member => member.userId == userId)), ct);

    // ---- Activity ---------------------------------------------------------------------------

    /// <summary>
    /// shared:{kind}:{id}:{author}:{hash of the words}:{cooldown window}. An identical repeat by the same author in the
    /// same window is the same key, so the unique index makes it a no-op even when two instances race.
    /// </summary>
    private string SharedKey(FeedSubjectKind kind, string subjectId, string authorId, string content, DateTime now)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)))[..16];
        var window = _options.BumpCooldown > TimeSpan.Zero ? now.Ticks / _options.BumpCooldown.Ticks : now.Ticks;
        return $"shared:{kind}:{subjectId}:{authorId}:{hash}:{window}";
    }

    /// <summary>The same words by the same author inside the cooldown add nothing (checked under the subject lock).</summary>
    private async Task<bool> RepeatedWithinCooldownAsync(Post card, string authorId, string content, DateTime now, CancellationToken ct)
    {
        var since = now - _options.BumpCooldown;
        return await _activities.Query().AnyAsync(activity => activity.postId == card.id
            && activity.kind == SharedKind
            && activity.actorId == authorId
            && (activity.text == content || (activity.text == null && activity.state == content))
            && activity.occurredAt > since, ct);
    }

    private async Task AddActivityAsync(
        Post card, string kind, string? text, string? actorId, string sourceKey, DateTime now, CancellationToken ct)
        => await _activities.AddAsync(new FeedActivity
        {
            id = Guid.NewGuid().ToString(),
            postId = card.id,
            kind = kind,
            text = text,
            actorId = actorId,
            occurredAt = now,
            sourceKey = sourceKey,
            createdAt = now,
        }, ct);

    /// <summary>A new activity: counted, and the card moves up only once per cooldown (otherwise only the badge updates).</summary>
    private void Advance(Post card, DateTime now)
    {
        card.activityCount++;
        card.updatedAt = now;
        BumpWhenCooledDown(card, now);
    }

    private void BumpWhenCooledDown(Post card, DateTime now)
    {
        if (card.lastActivityAt is null || now - card.lastActivityAt.Value >= _options.BumpCooldown)
            card.lastActivityAt = now;
    }

    /// <summary>
    /// Marks the task card as asking for help, in exactly the shape the projector leaves: a real HELP_WANTED post (so
    /// PostService's membership, one-per-task and audience rules apply and the asker keeps it), absorbed at once
    /// (retracted, <c>activityState = ABSORBED</c>), a HELP_REQUESTED activity keyed on that post, and
    /// <c>snapshot.helpWanted = true</c>. The projector's next pass finds all of it already applied.
    /// </summary>
    private async Task<(bool Marked, FeedPublishResult? Refusal)> MarkAskAsync(
        Post card, string taskId, string authorId, string? words, DateTime now, CancellationToken ct)
    {
        if (await _activities.Query().AnyAsync(activity => activity.postId == card.id
                && activity.kind == FeedActivityKinds.HelpRequested, ct))
            return (false, null);
        // A live or absorbed ask (taskId is unique) is the projector's to fold; a second would only collide.
        if (await _posts.Query().AnyAsync(post => post.taskId == taskId, ct))
            return (false, null);

        var created = await _postService.CreateAsync(new CreatePostDto
        {
            AuthorId = authorId,
            TaskId = taskId,
            Type = PostType.HELP_WANTED,
            Visibility = PostVisibility.PUBLIC,
            Content = words ?? DefaultAskText,
        }, ct);
        if (!created.IsSuccess)
            return (false, FeedPublishResult.Fail(
                created.Type == Common.Results.ResultType.Forbidden ? FeedPublishStatus.Forbidden : FeedPublishStatus.NotEligible,
                created.Error ?? NotEligibleMessage));

        var ask = await _posts.Query().SingleAsync(post => post.id == created.Value!.Id, ct);
        ask.retractedAt = now;
        ask.activityState = FeedStates.Absorbed;
        ask.updatedAt = now;

        var subject = new FeedSubjectRef(FeedSubjectKind.TASK, taskId);
        await AddActivityAsync(card, FeedActivityKinds.HelpRequested, words, authorId,
            FeedActivityKeys.Child(subject, FeedActivityKinds.HelpRequested, ask.id), now, ct);
        card.snapshot = WithHelpWanted(card.snapshot);
        Advance(card, now);
        return (true, null);
    }

    private static string WithHelpWanted(string? snapshot)
    {
        var node = (string.IsNullOrWhiteSpace(snapshot) ? null : System.Text.Json.Nodes.JsonNode.Parse(snapshot))
            as System.Text.Json.Nodes.JsonObject ?? new System.Text.Json.Nodes.JsonObject();
        node["helpWanted"] = true;
        return node.ToJsonString();
    }

    // ---- Limits -----------------------------------------------------------------------------

    /// <summary>
    /// At most Feed:PublishPerHour publishes that changed something per author per hour, counted from a durable audit row
    /// each one writes (an <c>Activity</c> of entityType FeedPublish), so deleting the post or editing an introduction
    /// cannot refund or dodge it, on every instance and on the old post.create route. Held under the author lock.
    /// </summary>
    private async Task<FeedPublishResult?> RateLimitAsync(string authorId, CancellationToken ct)
    {
        var since = Now() - RateWindow;
        var all = await _audit.Query()
            .Where(row => row.userId == authorId && row.entityType == PublishAuditEntity && row.createdAt > since)
            .Select(row => row.createdAt)
            .ToListAsync(ct);
        all.Sort();
        if (all.Count < _options.PublishPerHour)
            return null;

        // The window frees a slot when the (count - limit + 1)th oldest publish ages out.
        var freesAt = all[all.Count - _options.PublishPerHour] + RateWindow;
        var seconds = (int)Math.Ceiling((freesAt - Now()).TotalSeconds);
        return new FeedPublishResult(
            FeedPublishStatus.RateLimited,
            Error: $"You can share {_options.PublishPerHour} times an hour; try again later.",
            RetryAfterSeconds: Math.Max(seconds, 1));
    }

    private async Task RecordPublishAsync(string authorId, string entityId, string action, DateTime now, CancellationToken ct)
        => await _audit.AddAsync(new Activity
        {
            id = Guid.NewGuid().ToString(),
            userId = authorId,
            type = ActivityType.CREATED,
            entityType = PublishAuditEntity,
            entityId = entityId,
            action = action,
            createdAt = now,
        }, ct);

    /// <summary>The old post.create route through the same lock, limit and audit as a publish: one enforcement point.</summary>
    public async Task<FeedLegacyPostResult> CreatePostAsync(CreatePostDto dto, CancellationToken ct = default)
    {
        var clean = dto with { Content = FeedText.StripControl(dto.Content).Trim(), Title = dto.Title is null ? null : FeedText.StripControl(dto.Title) };
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            await _lock.AcquireAsync($"feed-publish-author:{clean.AuthorId}", ct);
            var limited = await RateLimitAsync(clean.AuthorId, ct);
            if (limited is not null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return new FeedLegacyPostResult(limited.RetryAfterSeconds, limited.Error, null);
            }

            var created = await _postService.CreateAsync(clean, ct);
            if (created.IsSuccess)
            {
                await RecordPublishAsync(clean.AuthorId, created.Value!.Id, "POST", Now(), ct);
                await _unitOfWork.SaveChangesAsync(ct);
                await _unitOfWork.CommitTransactionAsync(ct);
            }
            else
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            }

            return new FeedLegacyPostResult(null, null, created);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            _unitOfWork.ClearTrackedChanges();
            throw;
        }
    }

    /// <summary>Withdraws the author's own words from their SHARED and INTRODUCED activities on a card; never another member's.</summary>
    public async Task<FeedWordsResult> WithdrawWordsAsync(string authorId, string cardId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(authorId))
            return new FeedWordsResult(FeedPublishStatus.Unauthorized, Error: "A signed-in author is required");
        if (!FeedText.IsId(cardId))
            return new FeedWordsResult(FeedPublishStatus.NotFound, Error: "Not found");

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            await _lock.AcquireAsync($"feed-card:{cardId}", ct);
            var mine = await _activities.Query()
                .Where(activity => activity.postId == cardId && (activity.kind == SharedKind || activity.kind == IntroducedKind) && activity.actorId == authorId
                    && (activity.text != null || (activity.state != null && activity.state != WordsWithdrawnState)))
                .ToListAsync(ct);
            if (mine.Count == 0)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return new FeedWordsResult(FeedPublishStatus.NotFound, Error: "Not found");
            }

            foreach (var activity in mine)
            {
                activity.text = null;
                activity.state = WordsWithdrawnState;
            }

            await _unitOfWork.SaveChangesAsync(ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            return new FeedWordsResult(FeedPublishStatus.Ok, mine.Count);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            _unitOfWork.ClearTrackedChanges();
            throw;
        }
    }

    // ---- Moderation ----

    /// <summary>The MODERATED state value meaning "this retraction is what set retractedAt" (so a lift may clear it on a note).</summary>
    public const string SetRetractedMarker = "SET_RETRACTED";

    /// <summary>
    /// Retract and lift are serial per card: the card's own lock, then the subject's (the order publish uses after its author
    /// lock, so no cycle). Returns the card or the refusal; the locks end with the open transaction.
    /// </summary>
    private async Task<(Post? Card, FeedRetractResult? Refusal)> LockCardAsync(string cardId, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(FeedText.StripControl(reason)))
            return (null, new FeedRetractResult(FeedPublishStatus.Invalid, "A reason is required"));
        if (!FeedText.IsId(cardId))
            return (null, new FeedRetractResult(FeedPublishStatus.NotFound, "Card not found"));

        var subject = await _posts.Query().AsNoTracking().Where(post => post.id == cardId)
            .Select(post => new { post.subjectKind, post.subjectId }).FirstOrDefaultAsync(ct);
        if (subject is null)
            return (null, new FeedRetractResult(FeedPublishStatus.NotFound, "Card not found"));

        await _lock.AcquireAsync($"feed-card:{cardId}", ct);
        if (subject.subjectKind is { } kind && kind != FeedSubjectKind.NOTE && subject.subjectId is not null)
            await _lock.AcquireSubjectAsync(new FeedSubjectRef(kind, subject.subjectId), ct);

        // Read under the locks, so the answer reflects whatever the previous holder committed.
        var card = await _posts.Query().FirstOrDefaultAsync(post => post.id == cardId, ct);
        return card is null
            ? (null, new FeedRetractResult(FeedPublishStatus.NotFound, "Card not found"))
            : (card, null);
    }

    private async Task<DateTime?> LatestAsync(string cardId, string kind, CancellationToken ct)
        => await _activities.Query().Where(activity => activity.postId == cardId && activity.kind == kind)
            .MaxAsync(activity => (DateTime?)activity.occurredAt, ct);

    /// <summary>A moderation timestamp strictly later than <paramref name="after"/> (the rule FeedModeration.IsModerated reads).</summary>
    private DateTime StrictlyAfter(DateTime? after)
    {
        var now = Now();
        return after is { } earlier && now <= earlier ? earlier.AddMilliseconds(1) : now;
    }

    private async Task<bool> OperatorExistsAsync(string operatorId, CancellationToken ct)
        => !string.IsNullOrWhiteSpace(operatorId) && await _users.Query().AnyAsync(user => user.id == operatorId, ct);

    public async Task<FeedRetractResult> RetractAsync(string cardId, string operatorId, string reason, CancellationToken ct = default)
    {
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var (card, refusal) = await LockCardAsync(cardId, reason, ct);
            if (refusal is not null || card is null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return refusal!;
            }

            // The decision is the moderation state, never retractedAt: a card a lift left retracted is retractable again.
            var moderated = await LatestAsync(card.id, FeedActivityKinds.Moderated, ct);
            var lifted = await LatestAsync(card.id, FeedActivityKinds.ModerationLifted, ct);
            if (FeedModeration.IsModerated(moderated, lifted))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return new FeedRetractResult(FeedPublishStatus.Ok, AlreadyRetracted: true);
            }

            var now = StrictlyAfter(lifted);
            var setsRetracted = card.retractedAt is null;
            card.retractedAt ??= now;
            card.updatedAt = now;
            var trimmed = FeedText.StripControl(reason).Trim();
            await _activities.AddAsync(new FeedActivity
            {
                id = Guid.NewGuid().ToString(),
                postId = card.id,
                kind = FeedActivityKinds.Moderated,
                // Remembers whether THIS retraction set retractedAt, so a lift never resurrects a card someone else retracted.
                state = setsRetracted ? SetRetractedMarker : null,
                text = trimmed.Length > 500 ? trimmed[..500] : trimmed,
                actorId = await OperatorExistsAsync(operatorId, ct) ? operatorId : null,
                occurredAt = now,
                sourceKey = $"moderated:{card.id}:{now.Ticks}",
                createdAt = now,
            }, ct);
            await _unitOfWork.SaveChangesAsync(ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            _logger.LogWarning(
                "Feed card {CardId} ({SubjectKind} {SubjectId}) retracted by operator {OperatorActorId}: {Reason}",
                card.id, card.subjectKind, card.subjectId, FeedText.LogSafe(operatorId), FeedText.LogSafe(trimmed));
            return new FeedRetractResult(FeedPublishStatus.Ok);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            _unitOfWork.ClearTrackedChanges();
            throw;
        }
    }

    public async Task<FeedRetractResult> UnretractAsync(string cardId, string operatorId, string reason, CancellationToken ct = default)
    {
        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var (card, refusal) = await LockCardAsync(cardId, reason, ct);
            if (refusal is not null || card is null)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return refusal!;
            }

            var moderated = await LatestAsync(card.id, FeedActivityKinds.Moderated, ct);
            var lifted = await LatestAsync(card.id, FeedActivityKinds.ModerationLifted, ct);
            if (!FeedModeration.IsModerated(moderated, lifted))
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                return new FeedRetractResult(FeedPublishStatus.Ok, AlreadyRetracted: true);
            }

            var now = StrictlyAfter(moderated);
            var trimmed = FeedText.StripControl(reason).Trim();
            var lastModeration = await _activities.Query()
                .Where(activity => activity.postId == card.id && activity.kind == FeedActivityKinds.Moderated && activity.occurredAt == moderated)
                .Select(activity => activity.state)
                .FirstOrDefaultAsync(ct);
            await _activities.AddAsync(new FeedActivity
            {
                id = Guid.NewGuid().ToString(),
                postId = card.id,
                kind = FeedActivityKinds.ModerationLifted,
                text = trimmed.Length > 500 ? trimmed[..500] : trimmed,
                actorId = await OperatorExistsAsync(operatorId, ct) ? operatorId : null,
                occurredAt = now,
                sourceKey = $"moderation-lifted:{card.id}:{now.Ticks}",
                createdAt = now,
            }, ct);

            // A person's note has no projector to restore it, so the lift completes here - but only if moderation is what
            // retracted it. A projector card stays retracted until the projector re-checks its object.
            if (!FeedProjectionRules.IsProjectorWritten(card) && card.retractedAt is not null && lastModeration == SetRetractedMarker)
            {
                card.retractedAt = null;
                card.updatedAt = now;
            }

            await _unitOfWork.SaveChangesAsync(ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            _logger.LogWarning(
                "Feed card {CardId} ({SubjectKind} {SubjectId}) moderation lifted by operator {OperatorActorId}: {Reason}",
                card.id, card.subjectKind, card.subjectId, FeedText.LogSafe(operatorId), FeedText.LogSafe(trimmed));
            return new FeedRetractResult(FeedPublishStatus.Ok);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            _unitOfWork.ClearTrackedChanges();
            throw;
        }
    }
}
