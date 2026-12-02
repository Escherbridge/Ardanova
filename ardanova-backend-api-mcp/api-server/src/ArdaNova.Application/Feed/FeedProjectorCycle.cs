namespace ArdaNova.Application.Feed;

using ArdaNova.Application.Common.Interfaces;
using ArdaNova.Domain.Models.Entities;
using ArdaNova.Domain.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Pull projector: reads committed source rows and makes the feed envelopes match them. Plan, then apply,
/// so a dry run is the same code with the writes left off. See Feed/AGENTS.md.
/// </summary>
public sealed class FeedProjectorCycle
{
    private readonly IFeedSourceReader _sources;
    private readonly IFeedEnvelopeStore _envelopes;
    private readonly IRepository<Post> _posts;
    private readonly FeedProjectorOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<FeedProjectorCycle> _logger;
    private readonly Settings.DirectoryOptions _directory;

    public FeedProjectorCycle(
        IFeedSourceReader sources,
        IFeedEnvelopeStore envelopes,
        IRepository<Post> posts,
        FeedProjectorOptions options,
        TimeProvider clock,
        ILogger<FeedProjectorCycle>? logger = null,
        Settings.DirectoryOptions? directory = null)
    {
        _directory = directory ?? Settings.DirectoryOptions.None;
        _sources = sources;
        _envelopes = envelopes;
        _posts = posts;
        _options = options;
        _clock = clock;
        _logger = logger ?? NullLogger<FeedProjectorCycle>.Instance;
    }

    /// <summary>
    /// One timed cycle: each kind read from its <paramref name="watermark"/> (stretched back over any stall), plus
    /// a full envelope reconciliation when a sweep is due. The watermark advances only for kinds read and applied.
    /// </summary>
    public Task<FeedProjectorRun> RunAsync(
        bool sweep, FeedProjectorWatermark watermark, CancellationToken ct = default, bool subjectSweep = false)
        => ExecuteAsync(new Pass(Sweep: sweep, DryRun: false, Watermark: watermark, SubjectSweep: subjectSweep), ct);

    /// <summary>The same pass with no window: every source row ever written, and every envelope re-checked.</summary>
    public Task<FeedProjectorRun> BackfillAsync(bool dryRun, CancellationToken ct = default)
        => ExecuteAsync(new Pass(Sweep: true, DryRun: dryRun, Watermark: null), ct);

    private async Task<FeedProjectorRun> ExecuteAsync(Pass pass, CancellationToken ct)
    {
        if (pass.DryRun)
        {
            var preview = await PlanAsync(pass, Now(), ct);
            return new FeedProjectorRun(
                FeedProjectorOutcome.Completed, true, pass.Sweep, preview.SourcesExamined, preview.Inserts.Count,
                preview.AlreadyProjected, 0, preview.Removals.Count, preview.Resyncs.Count, preview.Inserts,
                preview.SourceReadsFailed, preview.CardsFailed, preview.Retractions.Count, preview.Restores.Count,
                preview.Retags.Count, preview.Adoptions.Count, preview.Activities.Count, 0, preview.HelpFolds.Count, 0);
        }

        await using var runnerLock = await _envelopes.TryAcquireRunnerLockAsync(ct);
        if (runnerLock is null)
            return FeedProjectorRun.RunnerBusy;

        var startedAt = Now();
        var plan = await PlanAsync(pass, startedAt, ct);
        var run = await ApplyAsync(pass, plan, ct);

        // Only after the apply: a cycle that throws part-way leaves the mark where it was, so it is re-read.
        if (pass.Watermark is { } watermark)
        {
            foreach (var kind in plan.KindsRead)
                watermark.Advance(kind, startedAt);
            foreach (var kind in plan.SubjectKindsRead)
                watermark.Advance(kind, startedAt);
        }

        return run;
    }

    private async Task<Plan> PlanAsync(Pass pass, DateTime startedAt, CancellationToken ct)
    {
        var plan = new Plan();
        var sources = new List<FeedSource>();
        foreach (var kind in Enum.GetValues<FeedSourceType>())
        {
            DateTime? since = pass.Watermark is { } watermark
                ? watermark.SinceFor(kind, startedAt, _options.LookBack)
                : null;
            try
            {
                sources.AddRange(await _sources.ReadChangedSinceAsync(kind, since, ct));
                plan.KindsRead.Add(kind);
            }
            catch (Exception failure) when (!ct.IsCancellationRequested)
            {
                plan.SourceReadsFailed++;
                _logger.LogError(
                    failure,
                    "Feed projector: reading {SourceKind} failed; its rows wait for a later cycle, every other kind went ahead.",
                    kind);
            }
        }

        var subjectSources = new List<FeedSubjectSource>();
        foreach (var kind in FeedProjectionRules.SubjectOnlyKinds)
        {
            DateTime? since = pass.Watermark is { } watermark
                ? watermark.SinceFor(kind, startedAt, _options.LookBack)
                : null;
            try
            {
                subjectSources.AddRange(await _sources.ReadSubjectsChangedSinceAsync(kind, since, ct));
                plan.SubjectKindsRead.Add(kind);
            }
            catch (Exception failure) when (!ct.IsCancellationRequested)
            {
                plan.SourceReadsFailed++;
                _logger.LogError(
                    failure,
                    "Feed projector: reading {SubjectKind} failed; its rows wait for a later cycle, every other kind went ahead.",
                    kind);
            }
        }

        plan.SourcesExamined = sources.Count + subjectSources.Count;
        await PlanSourcesAsync(sources, subjectSources, plan, ct);
        if (pass.Sweep)
            await PlanSweepAsync(plan, ct, subjectOnly: false);
        else if (pass.SubjectSweep)
            await PlanSweepAsync(plan, ct, subjectOnly: true);
        return plan;
    }

    /// <summary>Every source the window saw: insert its missing card, re-judge the one it has, and fold its history into its parent's card.</summary>
    private async Task PlanSourcesAsync(
        IReadOnlyList<FeedSource> sources,
        IReadOnlyList<FeedSubjectSource> subjectSources,
        Plan plan,
        CancellationToken ct)
    {
        var wanted = new List<(FeedSource Source, FeedCardEvaluation Evaluation)>(sources.Count);
        foreach (var source in sources)
        {
            try
            {
                wanted.Add((source, FeedProjectionRules.Evaluate(source)));
                plan.AddHistory(FeedProjectionRules.ActivitiesOf(source), FeedProjectionRules.HelpPostOf(source));
                plan.NoteWithoutHelp(FeedProjectionRules.TaskWithoutHelp(source));
            }
            catch (Exception failure)
            {
                CardFailed(plan, failure, "judging", source.Kind, source.Id);
            }
        }

        var wantedSubjects = new List<(FeedSubjectSource Source, FeedCardEvaluation Evaluation)>(subjectSources.Count);
        foreach (var source in subjectSources)
        {
            try
            {
                wantedSubjects.Add((source, EvaluateSubject(source)));
                plan.AddHistory(FeedProjectionRules.ActivitiesOf(source), null);
            }
            catch (Exception failure)
            {
                CardFailed(plan, failure, "judging", null, $"{source.Kind}:{source.Id}");
            }
        }

        // A legacy milestone, funding or member card is left to the sweep (and the backfill): its source's history is
        // already folded into the parent above, so the window never needs to find the old card.
        var keys = wanted
            .Where(item => !FeedProjectionRules.FoldsIntoParent(item.Source.Kind))
            .Select(item => new FeedSourceKey(item.Source.Kind, item.Source.Id))
            .ToHashSet();
        var subjects = wanted
            .Select(item => FeedProjectionRules.SubjectOf(item.Source))
            .Where(subject => subject is not null)
            .Select(subject => subject!.Value)
            .Concat(wantedSubjects.Select(item => item.Source.Ref))
            .ToHashSet();

        var existing = await FindStoredAsync(keys, subjects, ct);
        foreach (var (source, evaluation) in wanted)
        {
            if (FeedProjectionRules.FoldsIntoParent(source.Kind))
                continue;

            try
            {
                var key = new FeedSourceKey(source.Kind, source.Id);
                var stored = existing.Resolve(key, FeedProjectionRules.SubjectOf(source));
                if (stored is not null)
                {
                    if (plan.Judge(stored, evaluation) && evaluation.Entry is not null)
                        plan.AlreadyProjected++;
                }
                else if (evaluation.Entry is not null)
                {
                    plan.Insert(evaluation.Entry);
                }
            }
            catch (Exception failure)
            {
                CardFailed(plan, failure, "judging", source.Kind, source.Id);
            }
        }

        foreach (var (source, evaluation) in wantedSubjects)
        {
            try
            {
                var stored = existing.Resolve(null, source.Ref);
                if (stored is not null)
                {
                    if (plan.Judge(stored, evaluation) && evaluation.Entry is not null)
                        plan.AlreadyProjected++;
                }
                else if (evaluation.Entry is not null)
                {
                    plan.Insert(evaluation.Entry);
                }
            }
            catch (Exception failure)
            {
                CardFailed(plan, failure, "judging", null, $"{source.Kind}:{source.Id}");
            }
        }
    }

    /// <summary>
    /// A deleted source leaves no row for the window to see, so it is found from the envelope side - and unlike
    /// <see cref="PlanSourcesAsync"/>'s window, this walks EVERY envelope, whatever its age: a time-filtered sweep
    /// never reconsiders a card whose source outlives the filter and only later loses its target or eligibility.
    /// See Feed/AGENTS.md §Sweep for the lock/batching trade-off.
    /// </summary>
    private async Task PlanSweepAsync(Plan plan, CancellationToken ct, bool subjectOnly)
    {
        // A subject-only sweep re-checks just the cards with no source type (member, proposal, product), on a shorter cadence.
        var cards = _posts.Query().Where(FeedProjectionRules.IsProjectorCard);
        if (subjectOnly)
        {
            var kinds = FeedProjectionRules.SubjectOnlyKinds.ToArray();
            cards = cards.Where(post => post.sourceType == null && post.subjectKind != null && kinds.Contains(post.subjectKind.Value));
        }

        var orphans = await cards
            .Where(FeedProjectionRules.HasLostItsTarget)
            .Select(post => post.id)
            .ToListAsync(ct);
        foreach (var orphan in orphans)
            plan.Remove(orphan);

        // One id per envelope is cheap to hold for the whole table; batching it in memory (not via a SQL
        // "WHERE id > cursor", which would need a translatable string ordering) keeps every wide read and
        // every per-kind source lookup below bounded to SweepBatchSize rows.
        var allIds = await cards
            .OrderBy(post => post.id)
            .Select(post => post.id)
            .ToListAsync(ct);

        foreach (var batchIds in allIds.Chunk(Math.Max(1, _options.SweepBatchSize)))
        {
            var pending = batchIds.Where(id => !plan.Removals.Contains(id)).ToArray();
            if (pending.Length == 0)
                continue;

            var stored = await ReadStoredAsync(_posts.Query().Where(post => pending.Contains(post.id)), ct);
            await SweepSourceKindsAsync(stored, plan, ct);
            await SweepSubjectKindsAsync(stored, plan, ct);
        }
    }

    /// <summary>Cards that have a source row of a FeedSourceType: their own key, or (a card a person published) their subject's source.</summary>
    private async Task SweepSourceKindsAsync(IReadOnlyList<StoredFeedEnvelope> stored, Plan plan, CancellationToken ct)
    {
        var byKind = stored
            .Select(card => (Card: card, Kind: SourceKindOf(card)))
            .Where(item => item.Kind is not null)
            .GroupBy(item => item.Kind!.Value);
        foreach (var kind in byKind)
        {
            var rowIds = kind.Select(item => RowIdOf(item.Card)).Distinct().ToList();
            Dictionary<string, FeedSource> current;
            try
            {
                current = (await _sources.ReadByIdsAsync(kind.Key, rowIds, ct)).ToDictionary(source => source.Id);
            }
            catch (Exception failure) when (!ct.IsCancellationRequested)
            {
                // An unreadable source is not a deleted one: these cards stay until a sweep can read it.
                plan.SourceReadsFailed++;
                _logger.LogError(
                    failure,
                    "Feed projector sweep: reading {SourceKind} failed; its {Count} cards were left as they are.",
                    kind.Key,
                    kind.Count());
                continue;
            }

            foreach (var (card, _) in kind)
            {
                try
                {
                    if (current.TryGetValue(RowIdOf(card), out var source))
                    {
                        plan.Judge(card, FeedProjectionRules.Evaluate(source));
                        plan.AddHistory(FeedProjectionRules.ActivitiesOf(source), FeedProjectionRules.HelpPostOf(source));
                        plan.NoteWithoutHelp(FeedProjectionRules.TaskWithoutHelp(source));
                    }
                    else
                    {
                        plan.Remove(card.Id);
                    }
                }
                catch (Exception failure)
                {
                    CardFailed(plan, failure, "judging", card.Key?.SourceType, card.Key?.SourceId ?? card.Id);
                }
            }
        }
    }

    private async Task SweepSubjectKindsAsync(IReadOnlyList<StoredFeedEnvelope> stored, Plan plan, CancellationToken ct)
    {
        var byKind = stored
            .Where(card => card.Key is null && card.SubjectKind is { } kind && FeedProjectionRules.SubjectOnlyKinds.Contains(kind))
            .GroupBy(card => card.SubjectKind!.Value);
        foreach (var kind in byKind)
        {
            Dictionary<string, FeedSubjectSource> current;
            try
            {
                current = (await _sources.ReadSubjectsByIdsAsync(
                        kind.Key, kind.Select(card => card.SubjectId!).Distinct().ToList(), ct))
                    .ToDictionary(source => source.Id);
            }
            catch (Exception failure) when (!ct.IsCancellationRequested)
            {
                plan.SourceReadsFailed++;
                _logger.LogError(
                    failure,
                    "Feed projector sweep: reading {SubjectKind} failed; its {Count} cards were left as they are.",
                    kind.Key,
                    kind.Count());
                continue;
            }

            foreach (var card in kind)
            {
                try
                {
                    if (card.SubjectId is { } id && current.TryGetValue(id, out var source))
                    {
                        plan.Judge(card, EvaluateSubject(source));
                        plan.AddHistory(FeedProjectionRules.ActivitiesOf(source), null);
                    }
                    else
                    {
                        plan.Remove(card.Id);
                    }
                }
                catch (Exception failure)
                {
                    CardFailed(plan, failure, "judging", null, $"{kind.Key}:{card.SubjectId}");
                }
            }
        }
    }

    private static FeedSourceType? SourceKindOf(StoredFeedEnvelope card)
        => card.Key?.SourceType ?? FeedProjectionRules.CanonicalSourceType(card.SubjectKind);

    private static string RowIdOf(StoredFeedEnvelope card)
        => card.Key is { } key ? FeedProjectionRules.RowIdOf(key) : card.SubjectId!;

    /// <summary>Removals first, so a card replaced for having moved never collides with its own replacement.</summary>
    private async Task<FeedProjectorRun> ApplyAsync(Pass pass, Plan plan, CancellationToken ct)
    {
        var now = Now();
        // Deleted in the same bounded batches the plan was read in: one sweep's worth of removals never
        // becomes a single unbounded DELETE/transaction, however many stale envelopes it found.
        var removed = 0;
        foreach (var batch in plan.Removals.Chunk(Math.Max(1, _options.SweepBatchSize)))
        {
            try
            {
                removed += await _envelopes.RemoveAsync(batch, ct);
            }
            catch (Exception failure) when (!ct.IsCancellationRequested)
            {
                // One bad envelope must not keep the rest of its batch on the feed: retry them one at a time.
                _logger.LogWarning(failure, "Feed projector: removing a batch of {Count} cards failed; retrying one by one.", batch.Length);
                foreach (var envelopeId in batch)
                {
                    try
                    {
                        removed += await _envelopes.RemoveAsync([envelopeId], ct);
                    }
                    catch (Exception single) when (!ct.IsCancellationRequested)
                    {
                        CardFailed(plan, single, "removing", null, envelopeId);
                    }
                }
            }
        }

        var retracted = 0;
        foreach (var batch in plan.Retractions.Chunk(Math.Max(1, _options.SweepBatchSize)))
        {
            try
            {
                retracted += await _envelopes.RetractAsync(batch, now, ct);
            }
            catch (Exception failure) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(failure, "Feed projector: retracting a batch of {Count} cards failed; retrying one by one.", batch.Length);
                foreach (var envelopeId in batch)
                {
                    try
                    {
                        retracted += await _envelopes.RetractAsync([envelopeId], now, ct);
                    }
                    catch (Exception single) when (!ct.IsCancellationRequested)
                    {
                        CardFailed(plan, single, "retracting", null, envelopeId);
                    }
                }
            }
        }

        var restored = 0;
        foreach (var (envelopeId, visibility) in plan.Restores)
        {
            try
            {
                restored += await _envelopes.RestoreAsync(envelopeId, visibility, now, ct);
            }
            catch (Exception failure) when (!ct.IsCancellationRequested)
            {
                CardFailed(plan, failure, "restoring", null, envelopeId);
            }
        }

        var resynced = 0;
        foreach (var (envelopeId, visibility) in plan.Resyncs)
        {
            try
            {
                resynced += await _envelopes.SetVisibilityAsync(envelopeId, visibility, now, ct);
            }
            catch (Exception failure) when (!ct.IsCancellationRequested)
            {
                CardFailed(plan, failure, "re-audiencing", null, envelopeId);
            }
        }

        var retagged = 0;
        foreach (var (envelopeId, hashtags) in plan.Retags)
        {
            try
            {
                retagged += await _envelopes.SetHashtagsAsync(envelopeId, hashtags, ct);
            }
            catch (Exception failure) when (!ct.IsCancellationRequested)
            {
                CardFailed(plan, failure, "re-tagging", null, envelopeId);
            }
        }

        // A card written before subjects existed gets its subject first, so the folds below can find it.
        var adopted = 0;
        foreach (var (envelopeId, facts) in plan.Adoptions)
        {
            try
            {
                adopted += await _envelopes.AdoptSubjectAsync(envelopeId, facts.Ref, facts.State, facts.Snapshot, now, ct);
            }
            catch (Exception failure) when (!ct.IsCancellationRequested)
            {
                CardFailed(plan, failure, "adopting", null, envelopeId);
            }
        }

        foreach (var (envelopeId, snapshot) in plan.Snapshots)
        {
            try
            {
                await _envelopes.SetSnapshotAsync(envelopeId, snapshot, now, ct);
            }
            catch (Exception failure) when (!ct.IsCancellationRequested)
            {
                CardFailed(plan, failure, "re-drawing", null, envelopeId);
            }
        }

        var projected = 0;
        var activitiesWritten = 0;
        var alreadyProjected = plan.AlreadyProjected;
        var targetsGone = 0;
        foreach (var envelope in plan.Inserts)
        {
            try
            {
                switch (await _envelopes.InsertAsync(envelope, now, ct))
                {
                    case FeedInsertOutcome.Inserted:
                        projected++;
                        activitiesWritten += envelope.Subject?.Activities.Count ?? 0;
                        break;
                    case FeedInsertOutcome.AlreadyProjected:
                        alreadyProjected++;
                        break;
                    case FeedInsertOutcome.TargetGone:
                        targetsGone++;
                        break;
                }
            }
            catch (Exception failure) when (!ct.IsCancellationRequested)
            {
                CardFailed(plan, failure, "inserting", envelope.Key?.SourceType, envelope.Key?.SourceId ?? envelope.Identity);
            }
        }

        // Folds go last, oldest first: the cards they land on exist by now, and the state ends on the newest event.
        var deferred = 0;
        var outcomes = new Dictionary<string, FeedActivityOutcome>(StringComparer.Ordinal);
        foreach (var activity in plan.Activities.OrderBy(write => write.OccurredAt).ThenBy(write => write.SourceKey, StringComparer.Ordinal))
        {
            try
            {
                var outcome = await _envelopes.ApplyActivityAsync(activity, now, _options.BumpCooldown, ct);
                outcomes[activity.SourceKey] = outcome;
                switch (outcome)
                {
                    case FeedActivityOutcome.Applied:
                        activitiesWritten++;
                        break;
                    case FeedActivityOutcome.NoCard:
                        deferred++;
                        break;
                }
            }
            catch (Exception failure) when (!ct.IsCancellationRequested)
            {
                CardFailed(plan, failure, "folding", null, activity.SourceKey);
            }
        }

        // A help request is on its task's card now (or already was): the person's post stops being a second card.
        var helpAbsorbed = 0;
        foreach (var (helpPostId, activityKey) in plan.HelpFolds)
        {
            if (!outcomes.TryGetValue(activityKey, out var outcome)
                || outcome is not (FeedActivityOutcome.Applied or FeedActivityOutcome.AlreadyApplied))
            {
                continue;
            }

            try
            {
                helpAbsorbed += await _envelopes.AbsorbHelpRequestAsync(helpPostId, now, ct);
            }
            catch (Exception failure) when (!ct.IsCancellationRequested)
            {
                CardFailed(plan, failure, "absorbing", null, helpPostId);
            }
        }

        // A help request that is gone (withdrawn, deleted, made private) clears the help state on its task's card.
        var helpWithdrawn = 0;
        foreach (var batch in plan.TasksWithoutHelp.Chunk(Math.Max(1, _options.SweepBatchSize)))
        {
            try
            {
                helpWithdrawn += await _envelopes.WithdrawHelpRequestsAsync(batch, now, _options.BumpCooldown, ct);
            }
            catch (Exception failure) when (!ct.IsCancellationRequested)
            {
                CardFailed(plan, failure, "withdrawing help on", null, $"{batch.Length} tasks");
            }
        }

        return new FeedProjectorRun(
            FeedProjectorOutcome.Completed, false, pass.Sweep, plan.SourcesExamined, projected, alreadyProjected,
            targetsGone, removed, resynced, [], plan.SourceReadsFailed, plan.CardsFailed, retracted, restored, retagged,
            adopted, activitiesWritten, deferred, helpAbsorbed, helpWithdrawn);
    }

    /// <summary>
    /// The stored cards for these keys and subjects: one query per source kind (so each is a seek on
    /// (sourceType, sourceId)) and one per subject kind. A subject held by several legacy cards resolves to the oldest.
    /// </summary>
    private async Task<StoredCards> FindStoredAsync(
        IReadOnlyCollection<FeedSourceKey> keys,
        IReadOnlyCollection<FeedSubjectRef> subjects,
        CancellationToken ct)
    {
        var stored = new StoredCards();
        foreach (var kind in keys.GroupBy(key => key.SourceType))
        {
            var sourceIds = kind.Select(key => key.SourceId).Distinct().ToArray();
            var rows = await ReadStoredAsync(
                _posts.Query().Where(FeedProjectionRules.IsEnvelopeOf(kind.Key, sourceIds)), ct);
            foreach (var envelope in rows)
                stored.ByKey[envelope.Key!.Value] = envelope;
        }

        foreach (var kind in subjects.GroupBy(subject => subject.Kind))
        {
            var kindValue = kind.Key;
            var subjectIds = kind.Select(subject => subject.Id).Distinct().ToArray();
            var rows = await ReadStoredAsync(
                _posts.Query().Where(post => post.subjectKind == kindValue && subjectIds.Contains(post.subjectId!)), ct);
            foreach (var envelope in rows.OrderBy(row => row.CreatedAt).ThenBy(row => row.Id, StringComparer.Ordinal))
                stored.BySubject.TryAdd(new FeedSubjectRef(kindValue, envelope.SubjectId!), envelope);
        }

        return stored;
    }

    private static async Task<List<StoredFeedEnvelope>> ReadStoredAsync(IQueryable<Post> envelopes, CancellationToken ct)
        => (await envelopes
                .Select(post => new
                {
                    post.id,
                    post.sourceType,
                    post.sourceId,
                    post.visibility,
                    post.projectId,
                    post.guildId,
                    post.opportunityId,
                    post.eventId,
                    post.retractedAt,
                    post.hashtags,
                    post.subjectKind,
                    post.subjectId,
                    post.activityState,
                    post.snapshot,
                    post.createdAt,
                })
                .ToListAsync(ct))
            .Select(row => new StoredFeedEnvelope(
                row.id,
                row.sourceType is { } sourceType ? new FeedSourceKey(sourceType, row.sourceId!) : null,
                row.visibility,
                new FeedEnvelopeTargets(row.projectId, row.guildId, row.opportunityId, row.eventId),
                row.retractedAt,
                row.hashtags,
                row.subjectKind,
                row.subjectId,
                row.activityState,
                row.snapshot,
                row.createdAt))
            .ToList();

    private void CardFailed(Plan plan, Exception failure, string step, FeedSourceType? kind, string id)
    {
        plan.CardsFailed++;
        _logger.LogError(
            failure,
            "Feed projector: {Step} the card for {SourceKind} {Id} failed; skipped, the rest of the pass went ahead.",
            step,
            kind?.ToString() ?? "envelope",
            id);
    }

    /// <summary>A hidden account (Directory:HiddenAccountIdPrefixes) is judged as an incomplete sign-up: no "joined" card, and a stored one is retracted.</summary>
    private FeedCardEvaluation EvaluateSubject(FeedSubjectSource source)
        => source is MemberSource member && _directory.Hides(member.Id)
            ? FeedProjectionRules.Evaluate(member with { EmailVerified = null })
            : FeedProjectionRules.Evaluate(source);

    private DateTime Now() => _clock.GetUtcNow().UtcDateTime;

    /// <summary>A null watermark is the backfill: no window at all.</summary>
    private sealed record Pass(bool Sweep, bool DryRun, FeedProjectorWatermark? Watermark, bool SubjectSweep = false);

    /// <summary>Stored cards found by source key and by subject; the key wins, the subject finds cards written without one.</summary>
    private sealed class StoredCards
    {
        public Dictionary<FeedSourceKey, StoredFeedEnvelope> ByKey { get; } = new();
        public Dictionary<FeedSubjectRef, StoredFeedEnvelope> BySubject { get; } = new();

        public StoredFeedEnvelope? Resolve(FeedSourceKey? key, FeedSubjectRef? subject)
        {
            if (key is { } byKey && ByKey.TryGetValue(byKey, out var found))
                return found;
            return subject is { } bySubject && BySubject.TryGetValue(bySubject, out var held) ? held : null;
        }
    }

    private sealed class Plan
    {
        private readonly HashSet<string> _insertIdentities = new(StringComparer.Ordinal);
        private readonly HashSet<string> _activityKeys = new(StringComparer.Ordinal);

        public int SourcesExamined { get; set; }
        public int AlreadyProjected { get; set; }
        public int SourceReadsFailed { get; set; }
        public int CardsFailed { get; set; }
        public HashSet<FeedSourceType> KindsRead { get; } = new();
        public HashSet<FeedSubjectKind> SubjectKindsRead { get; } = new();
        public List<FeedEnvelope> Inserts { get; } = [];
        public HashSet<string> Removals { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Retractions { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, PostVisibility> Restores { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, PostVisibility> Resyncs { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string[]> Retags { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, FeedCardFacts> Adoptions { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Snapshots { get; } = new(StringComparer.Ordinal);
        public List<FeedActivityWrite> Activities { get; } = [];
        public HashSet<string> TasksWithoutHelp { get; } = new(StringComparer.Ordinal);

        public void NoteWithoutHelp(string? taskId)
        {
            if (taskId is not null)
                TasksWithoutHelp.Add(taskId);
        }

        /// <summary>Help-request post id, and the sourceKey of the activity that carries it onto the task's card.</summary>
        public List<(string HelpPostId, string ActivityKey)> HelpFolds { get; } = [];

        public void Insert(FeedEnvelope envelope)
        {
            if (_insertIdentities.Add(envelope.Identity))
                Inserts.Add(envelope);
        }

        /// <summary>Queues history for the cards it belongs to; the same event seen twice in one pass is queued once.</summary>
        public void AddHistory(IReadOnlyList<FeedActivityWrite> history, string? helpPostId)
        {
            foreach (var write in history)
            {
                if (_activityKeys.Add(write.SourceKey))
                    Activities.Add(write);
                if (helpPostId is not null && write.Kind == FeedActivityKinds.HelpRequested)
                    HelpFolds.Add((helpPostId, write.SourceKey));
            }
        }

        /// <summary>A removal outranks every other plan for the same card: its source is gone.</summary>
        public void Remove(string envelopeId)
        {
            Removals.Add(envelopeId);
            Retractions.Remove(envelopeId);
            Restores.Remove(envelopeId);
            Resyncs.Remove(envelopeId);
            Retags.Remove(envelopeId);
            Adoptions.Remove(envelopeId);
            Snapshots.Remove(envelopeId);
        }

        /// <summary>
        /// Re-judges a stored card against its source as it is now. True when the card stays or comes back (possibly
        /// to a new audience); false when it is withdrawn, or replaced because the rows it points at have changed.
        /// </summary>
        /// <remarks>See Feed/AGENTS.md §Retraction: a source that still exists never costs its card's engagement.</remarks>
        public bool Judge(StoredFeedEnvelope stored, FeedCardEvaluation evaluation)
        {
            if (Removals.Contains(stored.Id))
                return false;

            if (stored.Targets != evaluation.Targets)
            {
                // The targets gate who may see the card (a draft project hides its cards), so a card pointing at
                // the old rows is wrong about its audience: replace it, unless the source no longer earns entry.
                var replacement = evaluation.Entry;
                Remove(stored.Id);
                if (replacement is not null && IsSameCard(replacement, stored))
                    Insert(replacement);
                return false;
            }

            // The card keeps its row whatever happens next, so its tags follow the source's copy.
            var hashtags = evaluation.Hashtags;
            if (!(stored.Hashtags ?? []).SequenceEqual(hashtags, StringComparer.Ordinal))
                Retags[stored.Id] = hashtags;

            if (evaluation.Retained is not { } visibility)
            {
                // Withdrawn, not gone: keep the row (and everyone's replies and likes) out of every read.
                Restores.Remove(stored.Id);
                Resyncs.Remove(stored.Id);
                if (stored.RetractedAt is null)
                    Retractions.Add(stored.Id);
                return false;
            }

            Retractions.Remove(stored.Id);
            if (stored.RetractedAt is not null)
            {
                // Re-entry restores the SAME row: same id, same createdAt, engagement intact - never a fresh card.
                Restores[stored.Id] = visibility;
            }
            else if (visibility != stored.Visibility)
            {
                Resyncs[stored.Id] = visibility;
            }

            KeepSubjectCurrent(stored, evaluation.Facts);
            return true;
        }

        /// <summary>
        /// A card with no state yet is adopted; one whose object changed state gets that change folded in as an
        /// activity (the store re-checks under the subject lock); one whose facts drifted gets a fresh snapshot.
        /// </summary>
        private void KeepSubjectCurrent(StoredFeedEnvelope stored, FeedCardFacts? facts)
        {
            if (facts is null)
                return;

            if (stored.ActivityState is null || stored.SubjectKind is null or FeedSubjectKind.NOTE)
            {
                Adoptions[stored.Id] = facts;
                return;
            }

            // A project's or guild's own state never changes after it opens: what its card's state shows later
            // (a milestone, a member) is history folded in, so it is not a move for this check to undo.
            if (facts.Ref.Kind is not (FeedSubjectKind.PROJECT or FeedSubjectKind.GUILD)
                && FeedProjectionRules.TransitionTarget(stored.ActivityState, facts.State) is { } target)
            {
                var change = FeedProjectionRules.StateChange(facts, target, facts.TransitionAt);
                if (_activityKeys.Add(change.SourceKey))
                    Activities.Add(change);
            }

            if (!FeedSnapshots.SameFacts(stored.Snapshot, facts.Snapshot))
                Snapshots[stored.Id] = facts.Snapshot;
        }

        private static bool IsSameCard(FeedEnvelope replacement, StoredFeedEnvelope stored)
            => replacement.Key is { } key
                ? key == stored.Key
                : replacement.Subject is { } subject
                    && stored.SubjectKind == subject.Ref.Kind
                    && stored.SubjectId == subject.Ref.Id;
    }
}
