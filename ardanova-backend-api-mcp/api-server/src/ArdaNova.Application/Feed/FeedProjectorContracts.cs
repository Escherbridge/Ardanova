namespace ArdaNova.Application.Feed;

using ArdaNova.Domain.Models.Enums;

/// <summary>Reads COMMITTED feedable source rows; the rules, not the reader, decide what qualifies.</summary>
public interface IFeedSourceReader
{
    /// <summary>
    /// The rows of one kind with a relevant timestamp at or after <paramref name="since"/>; null reads every row.
    /// One kind per call so the cycle can isolate a kind whose read fails.
    /// </summary>
    Task<IReadOnlyList<FeedSource>> ReadChangedSinceAsync(
        FeedSourceType kind,
        DateTime? since,
        CancellationToken ct = default);

    /// <summary>The current state of the named rows of one kind; a row that no longer exists is absent.</summary>
    Task<IReadOnlyList<FeedSource>> ReadByIdsAsync(
        FeedSourceType kind,
        IReadOnlyCollection<string> rowIds,
        CancellationToken ct = default);

    /// <summary>The subject-only rows (member, proposal, product) changed since <paramref name="since"/>; null reads every row.</summary>
    Task<IReadOnlyList<FeedSubjectSource>> ReadSubjectsChangedSinceAsync(
        FeedSubjectKind kind,
        DateTime? since,
        CancellationToken ct = default);

    /// <summary>The current state of the named subject-only rows; a row that no longer exists is absent.</summary>
    Task<IReadOnlyList<FeedSubjectSource>> ReadSubjectsByIdsAsync(
        FeedSubjectKind kind,
        IReadOnlyCollection<string> ids,
        CancellationToken ct = default);
}

/// <summary>Envelope persistence and the single-runner lock; see Infrastructure/Feed/AGENTS.md.</summary>
public interface IFeedEnvelopeStore
{
    /// <summary>Takes the projector's cross-process lock, or returns null while another runner holds it.</summary>
    Task<IAsyncDisposable?> TryAcquireRunnerLockAsync(CancellationToken ct = default);

    /// <summary>Inserts one envelope; a row already holding its (sourceType, sourceId) is "already projected".</summary>
    Task<FeedInsertOutcome> InsertAsync(FeedEnvelope envelope, DateTime projectedAt, CancellationToken ct = default);

    /// <summary>Deletes envelopes and their likes, replies, bookmarks, shares and media; never a person's post.</summary>
    /// <remarks>Only for an envelope whose source row is GONE; a withdrawn source is <see cref="RetractAsync"/>.</remarks>
    Task<int> RemoveAsync(IReadOnlyCollection<string> envelopeIds, CancellationToken ct = default);

    /// <summary>Moves an envelope to the audience its source now has.</summary>
    Task<int> SetVisibilityAsync(
        string envelopeId,
        PostVisibility visibility,
        DateTime changedAt,
        CancellationToken ct = default);

    /// <summary>Withdraws live envelopes from every read, keeping the row and its engagement; never a person's post.</summary>
    Task<int> RetractAsync(IReadOnlyCollection<string> envelopeIds, DateTime retractedAt, CancellationToken ct = default);

    /// <summary>Puts a retracted envelope back, on the same row, with the audience its source now has.</summary>
    Task<int> RestoreAsync(
        string envelopeId,
        PostVisibility visibility,
        DateTime restoredAt,
        CancellationToken ct = default);

    /// <summary>Re-tags an envelope from its source's current copy; never a person's post.</summary>
    Task<int> SetHashtagsAsync(string envelopeId, string[] hashtags, CancellationToken ct = default);

    /// <summary>Stores a post's viewer-independent quality score (Post.trendingScore) and when it was computed.</summary>
    Task<int> SetQualityAsync(string postId, decimal quality, DateTime computedAt, CancellationToken ct = default);

    /// <summary>
    /// Folds one event into its object's card in one transaction under the subject's advisory lock: writes the
    /// FeedActivity row (unique sourceKey = idempotent), counts it, sets the state, and advances lastActivityAt only
    /// when <paramref name="bumpCooldown"/> has passed since the last bump.
    /// </summary>
    Task<FeedActivityOutcome> ApplyActivityAsync(
        FeedActivityWrite activity,
        DateTime now,
        TimeSpan bumpCooldown,
        CancellationToken ct = default);

    /// <summary>Gives a card written before subjects existed its subject, state and snapshot (no activity: its history is unknown).</summary>
    Task<int> AdoptSubjectAsync(
        string envelopeId,
        FeedSubjectRef subject,
        string state,
        string snapshot,
        DateTime now,
        CancellationToken ct = default);

    /// <summary>Re-draws a card's snapshot from its object's current facts, keeping the card's own state key.</summary>
    Task<int> SetSnapshotAsync(string envelopeId, string facts, DateTime now, CancellationToken ct = default);

    /// <summary>
    /// Withdraws a person's public HELP_WANTED post once its task's card carries the request as activity, so the ask
    /// is a flag on the task rather than a second card. Touches nothing but a live, public HELP_WANTED post.
    /// </summary>
    Task<int> AbsorbHelpRequestAsync(string helpPostId, DateTime now, CancellationToken ct = default);

    /// <summary>
    /// For tasks whose help request is gone, writes HELP_WITHDRAWN activity for each HELP_REQUESTED the card still
    /// carries, so the help state clears. Returns the activities written.
    /// </summary>
    Task<int> WithdrawHelpRequestsAsync(
        IReadOnlyCollection<string> taskIds,
        DateTime now,
        TimeSpan bumpCooldown,
        CancellationToken ct = default);

    /// <summary>Applies one bounded batch of subject backfill writes in a single transaction; see <see cref="FeedSubjectBackfill"/>.</summary>
    Task<FeedBackfillWrites> ApplyBackfillAsync(
        IReadOnlyList<FeedBackfillItem> items,
        DateTime now,
        TimeSpan bumpCooldown,
        CancellationToken ct = default);
}

/// <summary>What one envelope insert did.</summary>
public enum FeedInsertOutcome
{
    Inserted,

    /// <summary>The (sourceType, sourceId) unique index already holds this envelope: idempotent, not an error.</summary>
    AlreadyProjected,

    /// <summary>The author or a target row was deleted between the read and the insert.</summary>
    TargetGone,
}

public enum FeedProjectorOutcome
{
    Completed,

    /// <summary>Another runner holds the advisory lock; this pass wrote nothing.</summary>
    RunnerBusy,
}

/// <summary>What one projector pass did (or, for a dry run, would do).</summary>
/// <param name="SourceReadsFailed">Reads of one source kind that threw; those rows were skipped, never treated as deleted.</param>
/// <param name="CardsFailed">Single envelopes whose rule, insert, removal or re-audience threw; the rest went ahead.</param>
/// <param name="Retracted">Live cards withdrawn because their source, still present, no longer earns one.</param>
/// <param name="Restored">Retracted cards put back on the same row because their source earns one again.</param>
/// <param name="Retagged">Cards whose hashtags were re-read from their source's edited copy.</param>
/// <param name="Adopted">Cards written before subjects existed that were given their subject and state.</param>
/// <param name="ActivitiesWritten">FeedActivity rows folded into cards (state changes, milestones, joined members, help requests).</param>
/// <param name="ActivitiesDeferred">Folds with no card to land on yet; the source is read again while it is inside the window.</param>
/// <param name="HelpAbsorbed">HELP_WANTED posts hidden from the feed (still their author's) because their task's card now carries the request.</param>
/// <param name="HelpWithdrawn">HELP_WITHDRAWN activities written because a task's help request no longer exists.</param>
public sealed record FeedProjectorRun(
    FeedProjectorOutcome Outcome,
    bool DryRun,
    bool Swept,
    int SourcesExamined,
    int Projected,
    int AlreadyProjected,
    int TargetsGone,
    int Removed,
    int Resynced,
    IReadOnlyList<FeedEnvelope> PendingEnvelopes,
    int SourceReadsFailed = 0,
    int CardsFailed = 0,
    int Retracted = 0,
    int Restored = 0,
    int Retagged = 0,
    int Adopted = 0,
    int ActivitiesWritten = 0,
    int ActivitiesDeferred = 0,
    int HelpAbsorbed = 0,
    int HelpWithdrawn = 0)
{
    public static FeedProjectorRun RunnerBusy { get; } = new(
        FeedProjectorOutcome.RunnerBusy, false, false, 0, 0, 0, 0, 0, 0, []);

    /// <summary>True when the pass changed any row.</summary>
    public bool ChangedAnything
        => !DryRun && (Projected > 0 || Removed > 0 || Resynced > 0 || Retracted > 0 || Restored > 0 || Retagged > 0
            || Adopted > 0 || ActivitiesWritten > 0 || HelpAbsorbed > 0 || HelpWithdrawn > 0);

    /// <summary>True when part of the pass was skipped because something threw.</summary>
    public bool HadFailures => SourceReadsFailed > 0 || CardsFailed > 0;
}
