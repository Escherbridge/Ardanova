namespace ArdaNova.Application.Feed;

using System.Globalization;
using System.Text.Json;
using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>What the backfill does to one existing post.</summary>
public enum FeedBackfillKind
{
    /// <summary>A person's post, an update or a comment: subjectKind NOTE, lastActivityAt = coalesce(lastActivityAt, createdAt).</summary>
    Note,

    /// <summary>The oldest card of an object: it gets the subject, a state and a snapshot, and keeps its row.</summary>
    Canonical,

    /// <summary>A further card of an object: its event becomes a FeedActivity row on the canonical card, and it is retracted.</summary>
    Folded,
}

/// <param name="Subject">The object the card is about (Canonical), or whose card receives the activity (Folded).</param>
/// <param name="Activities">Folded: the one activity this card becomes.</param>
public sealed record FeedBackfillItem(
    string PostId,
    FeedBackfillKind Kind,
    FeedSubjectRef? Subject = null,
    string? State = null,
    string? Snapshot = null,
    IReadOnlyList<FeedActivityWrite>? Activities = null);

/// <summary>Rows one store batch changed.</summary>
/// <param name="Conflicts">Items skipped because another card already holds the subject or the row moved on (a re-run settles them).</param>
public sealed record FeedBackfillWrites(int Subjects, int Notes, int Folded, int Activities, int Conflicts = 0);

/// <summary>The query that proves the partial unique index on (subjectKind, subjectId) can ship: it must return no rows.</summary>
public static class FeedSubjectBackfillPrecheck
{
    /// <summary>Objects that still have more than one card; the index is "WHERE subjectKind &lt;&gt; 'NOTE'", so notes never count.</summary>
    public const string DuplicateSubjects =
        "SELECT \"subjectKind\", \"subjectId\", count(*) AS \"cards\" FROM \"Post\" "
        + "WHERE \"subjectKind\" <> 'NOTE' GROUP BY \"subjectKind\", \"subjectId\" HAVING count(*) > 1";

    /// <summary>Cards the backfill has not reached (no subject at all); only unresolved children of an object with no card remain.</summary>
    public const string UnprocessedCards = "SELECT count(*) FROM \"Post\" WHERE \"subjectKind\" IS NULL";
}

/// <summary>What one subject backfill did (or, for a dry run, would do).</summary>
/// <param name="Kept">Legacy cards NOT folded because their audience is narrower than the canonical card's (a team-only or retracted help request): they stay their own cards, marked NOTE.</param>
/// <param name="Unresolved">Further cards of an object that has no canonical card yet; left untouched (the projector retracts them).</param>
public sealed record FeedSubjectBackfillRun(
    FeedProjectorOutcome Outcome,
    bool DryRun,
    int Examined,
    int Subjects,
    int Notes,
    int Folded,
    int Activities,
    int Unresolved,
    int Conflicts,
    int Batches,
    int Kept = 0)
{
    public static FeedSubjectBackfillRun RunnerBusy { get; } = new(FeedProjectorOutcome.RunnerBusy, false, 0, 0, 0, 0, 0, 0, 0, 0);

    /// <summary>Rows written or that a dry run would write; zero on a second run.</summary>
    public int Writes => Subjects + Notes + Folded + Activities;
}

/// <summary>
/// Gives every existing card its subject (Feed/AGENTS.md §S1): one canonical card per object, the object's other
/// cards folded into it as FeedActivity rows and retracted (never deleted), written posts become NOTE. Plans in
/// memory, writes in bounded batches (one transaction each) through the store; a second run finds nothing to do.
/// </summary>
public sealed class FeedSubjectBackfill
{
    private readonly IRepository<Post> _posts;
    private readonly IFeedEnvelopeStore _store;
    private readonly FeedProjectorOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<FeedSubjectBackfill> _logger;

    public FeedSubjectBackfill(
        IRepository<Post> posts,
        IFeedEnvelopeStore store,
        FeedProjectorOptions options,
        TimeProvider clock,
        ILogger<FeedSubjectBackfill>? logger = null)
    {
        _posts = posts;
        _store = store;
        _options = options;
        _clock = clock;
        _logger = logger ?? NullLogger<FeedSubjectBackfill>.Instance;
    }

    /// <summary>The cards to write per transaction.</summary>
    public const int BatchSize = 200;

    public async Task<FeedSubjectBackfillRun> RunAsync(bool dryRun, CancellationToken ct = default)
    {
        if (dryRun)
            return await ExecuteAsync(dryRun: true, ct);

        await using var runnerLock = await _store.TryAcquireRunnerLockAsync(ct);
        return runnerLock is null ? FeedSubjectBackfillRun.RunnerBusy : await ExecuteAsync(dryRun: false, ct);
    }

    private async Task<FeedSubjectBackfillRun> ExecuteAsync(bool dryRun, CancellationToken ct)
    {
        var plan = await PlanAsync(ct);
        var writes = new FeedBackfillWrites(0, 0, 0, 0);
        var batches = 0;
        if (!dryRun)
        {
            var now = _clock.GetUtcNow().UtcDateTime;
            foreach (var batch in plan.Items.Chunk(BatchSize))
            {
                var done = await _store.ApplyBackfillAsync(batch, now, _options.BumpCooldown, ct);
                writes = new FeedBackfillWrites(
                    writes.Subjects + done.Subjects,
                    writes.Notes + done.Notes,
                    writes.Folded + done.Folded,
                    writes.Activities + done.Activities,
                    writes.Conflicts + done.Conflicts);
                batches++;
            }

            _logger.LogWarning(
                "Feed subject backfill: {Subjects} cards given a subject, {Notes} notes, {Folded} folded and retracted, {Activities} activities, {Unresolved} unresolved, {Conflicts} conflicts, in {Batches} batches.",
                writes.Subjects, writes.Notes, writes.Folded, writes.Activities, plan.Unresolved, writes.Conflicts, batches);
            if (plan.Kept > 0)
                _logger.LogWarning("Feed subject backfill: {Kept} legacy cards were not folded because their audience is narrower than their object's card.", plan.Kept);
        }

        return dryRun
            ? new FeedSubjectBackfillRun(
                FeedProjectorOutcome.Completed, true, plan.Examined,
                plan.Items.Count(item => item.Kind == FeedBackfillKind.Canonical),
                plan.Items.Count(item => item.Kind == FeedBackfillKind.Note),
                plan.Items.Count(item => item.Kind == FeedBackfillKind.Folded),
                plan.Items.Count(item => item.Kind == FeedBackfillKind.Folded),
                plan.Unresolved, 0, (int)Math.Ceiling(plan.Items.Count / (double)BatchSize), plan.Kept)
            : new FeedSubjectBackfillRun(
                FeedProjectorOutcome.Completed, false, plan.Examined, writes.Subjects, writes.Notes, writes.Folded,
                writes.Activities, plan.Unresolved, writes.Conflicts, batches, plan.Kept);
    }

    /// <summary>Plans from the posts that have no subject yet; pure over what it read, so a dry run is the same code.</summary>
    private async Task<Plan> PlanAsync(CancellationToken ct)
    {
        var rows = await _posts.Query()
            .Where(post => post.subjectKind == null)
            .Select(post => new LegacyCard(
                post.id, post.type, post.sourceType, post.sourceId, post.projectId, post.guildId, post.taskId,
                post.authorId, post.title, post.createdAt, post.visibility, post.retractedAt))
            .ToListAsync(ct);

        // Objects whose card already has its subject (an earlier run, or the projector): children fold onto those too.
        var parentIds = rows.Select(row => ClassifyParent(row)).Where(parent => parent is not null).Select(parent => parent!.Value)
            .Distinct().ToList();
        var heldKinds = parentIds.Select(parent => parent.Kind).Distinct().ToList();
        var heldIds = parentIds.Select(parent => parent.Id).Distinct().ToList();
        var held = parentIds.Count == 0
            ? new HashSet<FeedSubjectRef>()
            : (await _posts.Query()
                .Where(post => post.subjectKind != null && heldKinds.Contains(post.subjectKind.Value)
                    && post.subjectId != null && heldIds.Contains(post.subjectId))
                .Select(post => new { post.subjectKind, post.subjectId })
                .ToListAsync(ct))
            .Select(post => new FeedSubjectRef(post.subjectKind!.Value, post.subjectId!))
            .ToHashSet();

        return Plan.From(rows, held);
    }

    private static FeedSubjectRef? ClassifyParent(LegacyCard row) => Classify(row) switch
    {
        { Role: Role.Canonical } canonical => canonical.Subject,
        { Role: Role.Child } child => child.Subject,
        _ => null,
    };

    private static Classified Classify(LegacyCard row)
    {
        var classified = ClassifyByKind(row);
        // Folding must never widen who can read a card's text, and never states what no longer holds. Children fold only
        // into project, guild and task cards, which are PUBLIC (an EVENT card can be members-only but has no children), so
        // a narrower card stays its own card; a retracted card (a milestone un-completed, a member removed, a withdrawn ask)
        // is history that no longer holds and is never replayed onto its object.
        return classified.Role == Role.Child && (row.Visibility != PostVisibility.PUBLIC || row.RetractedAt is not null)
            ? new Classified(Role.Note, default, null, null, Withheld: true)
            : classified;
    }

    private static Classified ClassifyByKind(LegacyCard row)
    {
        switch (row.SourceType)
        {
            case FeedSourceType.PROJECT:
                return Canonical(FeedSubjectKind.PROJECT, row.SourceId, FeedStates.Published);
            case FeedSourceType.PROJECT_TASK:
                return Canonical(FeedSubjectKind.TASK, row.SourceId, FeedStates.Completed);
            case FeedSourceType.GUILD:
                return Canonical(FeedSubjectKind.GUILD, row.SourceId, FeedStates.Founded);
            case FeedSourceType.OPPORTUNITY:
                return Canonical(FeedSubjectKind.OPPORTUNITY, row.SourceId, FeedStates.Open);
            case FeedSourceType.EVENT:
                return Canonical(FeedSubjectKind.EVENT, row.SourceId, FeedStates.Scheduled);

            case FeedSourceType.PROJECT_MILESTONE when row.ProjectId is { } projectId:
                return Child(row, FeedSubjectKind.PROJECT, projectId, FeedActivityKinds.Milestone,
                    FeedStates.MilestoneCompleted, row.SourceId);
            case FeedSourceType.PROJECT_TOKEN_CONFIG when row.ProjectId is { } projectId && FundingPercentOf(row.SourceId) is { } percent:
                return Child(row, FeedSubjectKind.PROJECT, projectId, FeedActivityKinds.Funding,
                    FeedStates.Funding(percent), null);
            case FeedSourceType.PROJECT_MEMBER when row.ProjectId is { } projectId:
                return Child(row, FeedSubjectKind.PROJECT, projectId, FeedActivityKinds.MemberJoined,
                    FeedStates.MemberJoined, row.SourceId);
            case FeedSourceType.GUILD_MEMBER when row.GuildId is { } guildId:
                return Child(row, FeedSubjectKind.GUILD, guildId, FeedActivityKinds.MemberJoined,
                    FeedStates.MemberJoined, row.SourceId);
        }

        // A person's help request on a task is a flag on that task's card, not a second card.
        if (row.SourceType is null && row.Type == PostType.HELP_WANTED && row.TaskId is { } taskId)
            return Child(row, FeedSubjectKind.TASK, taskId, FeedActivityKinds.HelpRequested, null, row.Id);

        return new Classified(Role.Note, default, null, null);
    }

    private static Classified Canonical(FeedSubjectKind kind, string? id, string state)
        => id is null
            ? new Classified(Role.Note, default, null, null)
            : new Classified(Role.Canonical, new FeedSubjectRef(kind, id), state, null);

    private static Classified Child(
        LegacyCard row, FeedSubjectKind kind, string subjectId, string activityKind, string? state, string? discriminator)
    {
        var subject = new FeedSubjectRef(kind, subjectId);
        var write = new FeedActivityWrite(
            subject, activityKind, state, SetsState: state is not null && activityKind != FeedActivityKinds.HelpRequested,
            GuardsState: false, row.AuthorId, row.CreatedAt,
            FeedActivityKeys.Child(subject, state ?? activityKind, discriminator));
        return new Classified(Role.Child, subject, null, write);
    }

    /// <summary>The percent in a funding card's sourceId "{configId}:{percent}".</summary>
    private static int? FundingPercentOf(string? sourceId)
    {
        var separator = sourceId?.LastIndexOf(':') ?? -1;
        return separator > 0 && int.TryParse(sourceId![(separator + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var percent)
            ? percent
            : null;
    }

    private enum Role { Note, Canonical, Child }

    private sealed record Classified(Role Role, FeedSubjectRef Subject, string? State, FeedActivityWrite? Activity, bool Withheld = false);

    private sealed record LegacyCard(
        string Id, PostType Type, FeedSourceType? SourceType, string? SourceId, string? ProjectId, string? GuildId,
        string? TaskId, string AuthorId, string? Title, DateTime CreatedAt, PostVisibility Visibility, DateTime? RetractedAt);

    private sealed record Plan(IReadOnlyList<FeedBackfillItem> Items, int Examined, int Unresolved, int Kept)
    {
        public static Plan From(IReadOnlyList<LegacyCard> rows, IReadOnlySet<FeedSubjectRef> held)
        {
            var canonical = new Dictionary<FeedSubjectRef, (LegacyCard Row, string State)>();
            var duplicates = new List<(LegacyCard Row, FeedSubjectRef Subject)>();
            var children = new List<(LegacyCard Row, FeedSubjectRef Subject, FeedActivityWrite Write)>();
            var notes = new List<LegacyCard>();
            var kept = 0;
            foreach (var row in rows.OrderBy(row => row.CreatedAt).ThenBy(row => row.Id, StringComparer.Ordinal))
            {
                var classified = Classify(row);
                switch (classified.Role)
                {
                    case Role.Canonical when held.Contains(classified.Subject) || canonical.ContainsKey(classified.Subject):
                        duplicates.Add((row, classified.Subject));
                        break;
                    case Role.Canonical:
                        canonical[classified.Subject] = (row, classified.State!);
                        break;
                    case Role.Child:
                        children.Add((row, classified.Subject, classified.Activity!));
                        break;
                    default:
                        notes.Add(row);
                        if (classified.Withheld)
                            kept++;
                        break;
                }
            }

            var items = new List<FeedBackfillItem>();
            foreach (var (subject, (row, state)) in canonical)
            {
                var snapshot = JsonSerializer.Serialize(new { title = row.Title });
                items.Add(new FeedBackfillItem(row.Id, FeedBackfillKind.Canonical, subject, state, snapshot));
            }

            var unresolved = 0;
            foreach (var (row, subject, write) in children)
            {
                if (canonical.ContainsKey(subject) || held.Contains(subject))
                    items.Add(new FeedBackfillItem(row.Id, FeedBackfillKind.Folded, subject, Activities: [write]));
                else
                    unresolved++;
            }

            foreach (var (row, subject) in duplicates)
            {
                var write = new FeedActivityWrite(
                    subject, FeedActivityKinds.State, null, SetsState: false, GuardsState: false, row.AuthorId, row.CreatedAt,
                    FeedActivityKeys.Child(subject, "DUPLICATE", row.Id));
                items.Add(new FeedBackfillItem(row.Id, FeedBackfillKind.Folded, subject, Activities: [write]));
            }

            items.AddRange(notes.Select(row => new FeedBackfillItem(row.Id, FeedBackfillKind.Note)));
            return new Plan(items, rows.Count, unresolved, kept);
        }
    }
}
