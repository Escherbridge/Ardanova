namespace ArdaNova.Infrastructure.Feed;

using ArdaNova.Application.Feed;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using ArdaNova.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

/// <summary>
/// One card per object, enforced here until the partial unique index on (subjectKind, subjectId) ships: every write
/// that creates or folds into a subject's card runs in one transaction under that subject's advisory lock.
/// See Application/Feed/AGENTS.md §S2 Concurrency.
/// </summary>
public sealed partial class FeedEnvelopeStore
{
    /// <summary>The text hashed into a subject's transaction-scoped advisory lock; the publish lane takes the same lock.</summary>
    public static string SubjectLockText(FeedSubjectRef subject) => $"feed-subject:{subject.Kind}:{subject.Id}";

    /// <summary>Takes the subject's lock inside the caller's transaction; released at commit or rollback.</summary>
    public static Task LockSubjectAsync(ArdaNovaDbContext context, FeedSubjectRef subject, CancellationToken ct)
        => context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({SubjectLockText(subject)}, 0))", ct);

    /// <summary>Find-or-create under the subject lock: a second writer for the same object sees the first one's card.</summary>
    private async Task<FeedInsertOutcome> InsertSubjectCardAsync(
        Post post, FeedCardSubject subject, DateTime projectedAt, CancellationToken ct)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        var rows = new List<FeedActivity>();
        try
        {
            await LockSubjectAsync(_context, subject.Ref, ct);
            if (await _context.Posts.AnyAsync(
                    card => card.subjectKind == subject.Ref.Kind && card.subjectId == subject.Ref.Id, ct))
                return FeedInsertOutcome.AlreadyProjected;

            _context.Posts.Add(post);
            foreach (var activity in subject.Activities)
            {
                var row = ToRow(post.id, activity, projectedAt);
                rows.Add(row);
                _context.FeedActivities.Add(row);
            }

            await _context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return FeedInsertOutcome.Inserted;
        }
        catch (DbUpdateException failure) when (HasSqlState(failure, PostgresErrorCodes.UniqueViolation))
        {
            return FeedInsertOutcome.AlreadyProjected;
        }
        catch (DbUpdateException failure) when (HasSqlState(failure, PostgresErrorCodes.ForeignKeyViolation))
        {
            return FeedInsertOutcome.TargetGone;
        }
        finally
        {
            _context.Entry(post).State = EntityState.Detached;
            foreach (var row in rows)
                _context.Entry(row).State = EntityState.Detached;
        }
    }

    /// <inheritdoc/>
    public async Task<FeedActivityOutcome> ApplyActivityAsync(
        FeedActivityWrite activity,
        DateTime now,
        TimeSpan bumpCooldown,
        CancellationToken ct = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            await LockSubjectAsync(_context, activity.Subject, ct);
            var outcome = await FoldAsync(activity, now, bumpCooldown, ct);
            await transaction.CommitAsync(ct);
            return outcome;
        }
        catch (DbUpdateException failure) when (HasSqlState(failure, PostgresErrorCodes.UniqueViolation))
        {
            // Lost a race on the sourceKey to another writer: that writer's row is the fold.
            return FeedActivityOutcome.AlreadyApplied;
        }
        catch (DbUpdateException failure) when (HasSqlState(failure, PostgresErrorCodes.ForeignKeyViolation))
        {
            return FeedActivityOutcome.TargetGone;
        }
    }

    /// <summary>
    /// The fold itself, inside an open transaction that holds the subject's lock. A card already showing the
    /// state, or an activity whose sourceKey exists, is a no-op - so reading the same transition twice writes one row.
    /// </summary>
    private async Task<FeedActivityOutcome> FoldAsync(
        FeedActivityWrite activity, DateTime now, TimeSpan bumpCooldown, CancellationToken ct)
    {
        var card = await _context.Posts
            .Where(post => post.subjectKind == activity.Subject.Kind && post.subjectId == activity.Subject.Id)
            .OrderBy(post => post.createdAt).ThenBy(post => post.id)
            .FirstOrDefaultAsync(ct);
        if (card is null)
            return FeedActivityOutcome.NoCard;

        FeedActivity? row = null;
        try
        {
            if (await _context.FeedActivities.AnyAsync(existing => existing.sourceKey == activity.SourceKey, ct))
                return FeedActivityOutcome.AlreadyApplied;
            if (activity.GuardsState && AlreadyShows(card.activityState, activity.State))
                return FeedActivityOutcome.AlreadyApplied;

            var occurredAt = activity.OccurredAt > now ? now : activity.OccurredAt;
            var movesState = activity.SetsState && activity.State is not null
                && await MayMoveStateAsync(card, activity, occurredAt, ct);
            row = ToRow(card.id, activity with { OccurredAt = occurredAt }, now);
            _context.FeedActivities.Add(row);

            card.activityCount++;
            if (movesState)
            {
                card.activityState = activity.State;
                if (card.snapshot is not null)
                    card.snapshot = FeedSnapshots.WithState(card.snapshot, activity.State);
            }

            // The cooldown keeps one busy object from pinning itself to the top: state and count always move,
            // lastActivityAt only once per cooldown, and never backwards. A withdrawn ask is not news.
            if (activity.Kind != FeedActivityKinds.HelpWithdrawn)
                card.lastActivityAt = FeedBump.Next(card.lastActivityAt ?? card.createdAt, occurredAt, bumpCooldown);
            if (activity.CreditAuthorId is not null)
                card.authorId = activity.CreditAuthorId;
            card.updatedAt = now;

            await _context.SaveChangesAsync(ct);
            return FeedActivityOutcome.Applied;
        }
        finally
        {
            _context.Entry(card).State = EntityState.Detached;
            if (row is not null)
                _context.Entry(row).State = EntityState.Detached;
        }
    }

    /// <summary>
    /// The card's state follows the latest event by time, never the latest processed: a late-found old FUNDING_25 must
    /// not overwrite FUNDING_50. The object's own state change (GuardsState) is authoritative and always applies.
    /// </summary>
    private async Task<bool> MayMoveStateAsync(Post card, FeedActivityWrite activity, DateTime occurredAt, CancellationToken ct)
    {
        if (activity.GuardsState)
            return true;
        if (FeedStates.FundingPercent(activity.State) is { } mark && FeedStates.FundingPercent(card.activityState) is { } shown && shown > mark)
            return false;

        var latest = await _context.FeedActivities
            .Where(row => row.postId == card.id && row.state != null
                && row.kind != FeedActivityKinds.Updated && row.kind != FeedActivityKinds.HelpRequested)
            .MaxAsync(row => (DateTime?)row.occurredAt, ct);
        return latest is null || occurredAt >= latest;
    }

    /// <inheritdoc/>
    public async Task<int> WithdrawHelpRequestsAsync(
        IReadOnlyCollection<string> taskIds, DateTime now, TimeSpan bumpCooldown, CancellationToken ct = default)
    {
        var ids = taskIds.ToArray();
        if (ids.Length == 0)
            return 0;

        var rows = await (
                from activity in _context.FeedActivities.AsNoTracking()
                join card in _context.Posts.AsNoTracking() on activity.postId equals card.id
                where card.subjectKind == FeedSubjectKind.TASK && ids.Contains(card.subjectId!)
                    && (activity.kind == FeedActivityKinds.HelpRequested || activity.kind == FeedActivityKinds.HelpWithdrawn)
                select new { TaskId = card.subjectId, activity.kind, activity.sourceKey, activity.actorId })
            .ToListAsync(ct);

        var written = 0;
        foreach (var request in rows.Where(row => row.kind == FeedActivityKinds.HelpRequested))
        {
            var helpPostId = request.sourceKey[(request.sourceKey.LastIndexOf(':') + 1)..];
            var subject = new FeedSubjectRef(FeedSubjectKind.TASK, request.TaskId!);
            var key = FeedActivityKeys.Child(subject, FeedActivityKinds.HelpWithdrawn, helpPostId);
            if (rows.Any(row => row.sourceKey == key))
                continue;

            var withdrawal = new FeedActivityWrite(
                subject, FeedActivityKinds.HelpWithdrawn, null, SetsState: false, GuardsState: false, request.actorId, now, key);
            if (await ApplyActivityAsync(withdrawal, now, bumpCooldown, ct) == FeedActivityOutcome.Applied)
                written++;
        }

        return written;
    }

    /// <summary>True while the card's latest MODERATED activity has no later MODERATION_LIFTED (<see cref="FeedModeration"/>).</summary>
    public async Task<bool> IsModeratedAsync(string postId, CancellationToken ct)
    {
        var moderated = await _context.FeedActivities
            .Where(row => row.postId == postId && row.kind == FeedActivityKinds.Moderated)
            .MaxAsync(row => (DateTime?)row.occurredAt, ct);
        if (moderated is null)
            return false;
        var lifted = await _context.FeedActivities
            .Where(row => row.postId == postId && row.kind == FeedActivityKinds.ModerationLifted)
            .MaxAsync(row => (DateTime?)row.occurredAt, ct);
        return FeedModeration.IsModerated(moderated, lifted);
    }

    /// <summary>A card at OPEN already shows a REOPENED task's state, and the reverse: they are one state to a reader.</summary>
    private static bool AlreadyShows(string? shown, string? wanted)
        => shown is not null && wanted is not null
            && (shown == wanted
                || (shown == FeedStates.Reopened && wanted == FeedStates.Open));

    /// <inheritdoc/>
    public async Task<int> AdoptSubjectAsync(
        string envelopeId,
        FeedSubjectRef subject,
        string state,
        string snapshot,
        DateTime now,
        CancellationToken ct = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        await LockSubjectAsync(_context, subject, ct);
        // Another card already owns the subject (a duplicate the backfill will fold): this one stays as it is.
        if (await _context.Posts.AnyAsync(
                card => card.id != envelopeId && card.subjectKind == subject.Kind && card.subjectId == subject.Id, ct))
        {
            return 0;
        }

        var card = await _context.Posts
            .Where(post => post.id == envelopeId).Where(FeedProjectionRules.IsProjectorCard)
            .Where(post => post.subjectKind == null || post.subjectKind == FeedSubjectKind.NOTE || post.activityState == null)
            .FirstOrDefaultAsync(ct);
        if (card is null)
            return 0;

        try
        {
            card.subjectKind = subject.Kind;
            card.subjectId = subject.Id;
            card.activityState = state;
            card.snapshot = FeedSnapshots.WithState(snapshot, state);
            card.lastActivityAt ??= card.createdAt;
            card.updatedAt = now;
            await _context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return 1;
        }
        finally
        {
            _context.Entry(card).State = EntityState.Detached;
        }
    }

    /// <inheritdoc/>
    public async Task<int> SetSnapshotAsync(string envelopeId, string facts, DateTime now, CancellationToken ct = default)
    {
        var state = await _context.Posts.Where(post => post.id == envelopeId)
            .Select(post => post.activityState).FirstOrDefaultAsync(ct);
        var snapshot = FeedSnapshots.WithState(facts, state);
        return await _context.Posts
            .Where(post => post.id == envelopeId).Where(FeedProjectionRules.IsProjectorCard)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(post => post.snapshot, snapshot)
                .SetProperty(post => post.updatedAt, now), ct);
    }

    /// <inheritdoc/>
    public Task<int> AbsorbHelpRequestAsync(string helpPostId, DateTime now, CancellationToken ct = default)
        => _context.Posts
            .Where(post => post.id == helpPostId && post.type == PostType.HELP_WANTED && post.taskId != null
                && post.retractedAt == null && post.visibility == PostVisibility.PUBLIC)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(post => post.retractedAt, now)
                // The marker that keeps the ask its author's: TaskService and PostService honour it, the feed gate does not.
                .SetProperty(post => post.activityState, FeedStates.Absorbed)
                .SetProperty(post => post.subjectKind, post => post.subjectKind ?? FeedSubjectKind.NOTE)
                .SetProperty(post => post.updatedAt, now), ct);

    /// <inheritdoc/>
    public async Task<FeedBackfillWrites> ApplyBackfillAsync(
        IReadOnlyList<FeedBackfillItem> items,
        DateTime now,
        TimeSpan bumpCooldown,
        CancellationToken ct = default)
    {
        int subjects = 0, notes = 0, folded = 0, activities = 0, conflicts = 0;
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        // Canonical cards first: a card folded in this batch may be folded into one named earlier in it.
        foreach (var item in items.OrderBy(item => item.Kind))
        {
            switch (item.Kind)
            {
                case FeedBackfillKind.Note:
                    notes += await SetNoteAsync(item.PostId, retract: false, now, ct);
                    break;

                case FeedBackfillKind.Canonical:
                {
                    var subject = item.Subject!.Value;
                    await LockSubjectAsync(_context, subject, ct);
                    if (await _context.Posts.AnyAsync(
                            card => card.id != item.PostId && card.subjectKind == subject.Kind && card.subjectId == subject.Id, ct))
                    {
                        conflicts++;
                        break;
                    }

                    var set = await SetSubjectAsync(item, subject, now, ct);
                    subjects += set;
                    if (set == 0)
                        conflicts++;
                    break;
                }

                case FeedBackfillKind.Folded:
                {
                    var subject = item.Subject!.Value;
                    await LockSubjectAsync(_context, subject, ct);
                    var heldBy = await _context.Posts
                        .Where(post => post.subjectKind == subject.Kind && post.subjectId == subject.Id)
                        .OrderBy(post => post.createdAt).Select(post => post.id).FirstOrDefaultAsync(ct);
                    if (heldBy is not null && await IsModeratedAsync(heldBy, ct))
                    {
                        // Moderated: nothing is folded into it and nothing restores it; the legacy card stays as it is.
                        conflicts++;
                        await SetNoteAsync(item.PostId, retract: false, now, ct);
                        break;
                    }

                    var outcome = FeedActivityOutcome.AlreadyApplied;
                    foreach (var write in item.Activities ?? [])
                    {
                        outcome = await FoldAsync(write, now, bumpCooldown, ct);
                        if (outcome == FeedActivityOutcome.Applied)
                            activities++;
                    }

                    if (outcome == FeedActivityOutcome.NoCard)
                    {
                        conflicts++;
                        break;
                    }

                    folded += await SetNoteAsync(item.PostId, retract: true, now, ct);
                    break;
                }
            }
        }

        await transaction.CommitAsync(ct);
        return new FeedBackfillWrites(subjects, notes, folded, activities, conflicts);
    }

    /// <summary>Gives the oldest card of an object its subject; the row keeps its id, its audience and its engagement.</summary>
    private async Task<int> SetSubjectAsync(FeedBackfillItem item, FeedSubjectRef subject, DateTime now, CancellationToken ct)
    {
        var card = await _context.Posts.FirstOrDefaultAsync(post => post.id == item.PostId && post.subjectKind == null, ct);
        if (card is null)
            return 0;

        try
        {
            card.subjectKind = subject.Kind;
            card.subjectId = subject.Id;
            card.activityState = item.State;
            card.snapshot = FeedSnapshots.WithState(item.Snapshot ?? "{}", item.State);
            card.lastActivityAt ??= card.createdAt;
            card.updatedAt = now;
            await _context.SaveChangesAsync(ct);
            return 1;
        }
        finally
        {
            _context.Entry(card).State = EntityState.Detached;
        }
    }

    /// <summary>Marks a not-yet-subjected post NOTE (so a second run skips it); a folded card is also retracted, never deleted.</summary>
    private async Task<int> SetNoteAsync(string postId, bool retract, DateTime now, CancellationToken ct)
    {
        var post = await _context.Posts.FirstOrDefaultAsync(row => row.id == postId && row.subjectKind == null, ct);
        if (post is null)
            return 0;

        try
        {
            post.subjectKind = FeedSubjectKind.NOTE;
            post.lastActivityAt ??= post.createdAt;
            if (retract)
            {
                post.retractedAt ??= now;
                post.updatedAt = now;
            }

            await _context.SaveChangesAsync(ct);
            return 1;
        }
        finally
        {
            _context.Entry(post).State = EntityState.Detached;
        }
    }

    private static FeedActivity ToRow(string postId, FeedActivityWrite activity, DateTime createdAt) => new()
    {
        id = Guid.NewGuid().ToString(),
        postId = postId,
        kind = activity.Kind,
        state = activity.State,
        actorId = activity.ActorId,
        occurredAt = activity.OccurredAt,
        sourceKey = activity.SourceKey,
        createdAt = createdAt,
    };
}
