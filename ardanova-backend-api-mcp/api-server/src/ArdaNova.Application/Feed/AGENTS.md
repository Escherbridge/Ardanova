# Feed: projector (SR-03 Phase 1) and ranked read side (Phase 2)

Every feedable event becomes ONE envelope row in `Post`: `type` (PostType), provenance
`(sourceType, sourceId)` (UNIQUE, CHECK both-or-neither), and nullable target FKs
`projectId / guildId / opportunityId / eventId` (ON DELETE SET NULL). A post a person wrote keeps
`sourceType` NULL. The read side (Phase 2: retraction, hashtags, quality score, ranker, paging, cards) is
described from Â§Retraction on; the projector sections below it are Phase 1 unless marked.

## Why a pull projector

`FeedProjectorCycle` READS committed source rows and makes the envelopes match them. It is not an EF
`SaveChangesInterceptor` and not an edit to each domain service:

- Seven `BeginTransactionAsync` call sites in Application would let an interceptor project a change that
  later ROLLS BACK (a phantom funding card), and a unique-index race inside it would abort the domain write.
- A pull reader only ever sees what committed, and a failed insert costs one card, never a sponsorship.

The split mirrors the outbox: `FeedProjectorCycle` (this directory) holds every rule and decision;
`Infrastructure/Feed` holds the reader, the envelope store (unique-violation handling, child-row deletes,
the advisory lock) and the hosted timer.

## Mapping

`FeedProjectionRules.Enter` (does this row earn a card, for whom) and `Retain` (does a stored card stay,
for whom). Retain is never narrower than Enter, and never wider on privacy.

| source (FeedSourceType)        | envelope type                                       | audience                                                                        | author                               | enters when                             | leaves when                               |
| ------------------------------ | --------------------------------------------------- | ------------------------------------------------------------------------------- | ------------------------------------ | --------------------------------------- | ----------------------------------------- |
| Project (PROJECT)              | PROJECT_LAUNCHED                                    | PUBLIC                                                                          | creator                              | `publishedAt` set                       | project deleted                           |
| ProjectUpdate                  | PROJECT_UPDATE                                      | PUBLIC                                                                          | writer                               | created                                 | deleted                                   |
| ProjectMilestone               | MILESTONE                                           | PUBLIC                                                                          | `assigneeId`, else project creator   | `completedAt` set                       | deleted / `completedAt` cleared           |
| ProjectTask                    | TASK_COMPLETED                                      | PUBLIC                                                                          | `assignedToId`, else project creator | `completedAt` set                       | deleted / reopened                        |
| ProjectTokenConfig             | FUNDING_PROGRESS, sourceId `{cfgId}:{25,50,75,100}` | PUBLIC                                                                          | project creator                      | highest mark reached (only that one)    | config deleted                            |
| ProjectMember                  | MEMBER_JOINED                                       | PUBLIC                                                                          | the member                           | joined, unless they created the project | removed                                   |
| ProjectComment (root only)     | DISCUSSION                                          | PROJECT/MILESTONE target: PUBLIC; EPIC/SPRINT/FEATURE/PBI/TASK: PROJECT_MEMBERS | writer                               | created                                 | deleted                                   |
| Guild                          | GUILD_FOUNDED                                       | PUBLIC                                                                          | owner                                | created                                 | deleted                                   |
| GuildUpdate                    | GUILD_UPDATE                                        | PUBLIC                                                                          | writer                               | created                                 | deleted                                   |
| GuildMember                    | MEMBER_JOINED                                       | PUBLIC                                                                          | the member                           | joined, unless they own the guild       | removed                                   |
| Opportunity                    | OPPORTUNITY_OPENED                                  | PUBLIC                                                                          | poster                               | status OPEN                             | deleted / back to DRAFT                   |
| OpportunityUpdate              | OPPORTUNITY_UPDATE                                  | PUBLIC                                                                          | writer                               | created, opportunity not DRAFT          | deleted / opportunity re-drafted          |
| OpportunityComment (root only) | DISCUSSION                                          | PUBLIC                                                                          | writer                               | created, opportunity not DRAFT          | deleted / opportunity re-drafted          |
| Event                          | EVENT_SCHEDULED                                     | the event's own: PUBLIC / PROJECT_MEMBERS / GUILD_MEMBERS                       | organizer                            | SCHEDULED or LIVE, not INVITE_ONLY      | deleted / DRAFT / CANCELLED / INVITE_ONLY |

Proposals and products are excluded for MVP. (Superseded by §S2 + S1 at the end: milestone, funding and member rows now fold into their parent's card, and proposals, products and members are carded.)

"Leaves when" splits in two since Phase 2 (Â§Retraction): a source that is **deleted** loses its card (hard
delete, with its engagement); a source that still exists but stops earning one (DRAFT, CANCELLED, INVITE_ONLY,
`completedAt` cleared) has its card **retracted** - kept, hidden from every read, restored on re-entry.

Project-scoped envelopes (including an opportunity's or event's project) carry `projectId`, so
`PostService.OnAVisibleProject` hides every card of a DRAFT project from strangers, exactly as it hides its
field notes. Guilds have no draft state.

Choices the data model forced (reported to the lane owner):

- **No "opened at" / "scheduled at" columns.** Opportunity and Event entry is observed through `updatedAt`
  plus status, and the card's time is the `updatedAt` at first projection. A DRAFT â†’ OPEN â†’ CLOSED flip
  inside one look-back window is missed (rare; a backfill does not recover it either).
- **Funding projects the HIGHEST mark only.** 10% â†’ 60% in one sponsorship writes `:50`, not `:25` and
  `:50`. A mark stays once reached (a refund does not retract "reached 50%"). Goal and raise are read
  through `ProjectFundingLedger` and never leave the rule: metadata is `{"percent":N}` and nothing else -
  no backer, no amount, whatever `showBackerName` says, because the reader never loads investments.
- **Replies are not cards.** Only root comments become DISCUSSION; a card's metadata
  `{"thread":{source,targetType?,targetId?,opportunityId?,commentId}}` deep-links the native thread, and
  `PostService.AddCommentAsync` refuses a reply on a DISCUSSION envelope so there is never a second thread.
- **`ProjectMilestoneService.UpdateAsync` can set status COMPLETED without stamping `completedAt`**; only
  `CompleteAsync` stamps it, so only that path produces a MILESTONE card.
- **Founder / guild owner are not "joined" news**: `ProjectMember.userId == Project.createdById` and
  `GuildMember.userId == Guild.ownerId` are skipped (guild creation already writes the owner's row).
- **TASK_COMPLETED / MILESTONE credit the person who did the work** (owner decision, review round 1):
  `assignedToId` (task) / `assigneeId` (milestone), else the project creator. The assignee is already public on
  task reads (`TaskDto.AssignedToId`/`AssignedTo`), so the card publishes nothing new. The credit is fixed at
  projection: re-assigning a finished task does not re-author its card. No milestone endpoint sets `assigneeId`
  yet, so milestone cards credit the founder until one does.

## Windows (`Infrastructure/Feed/FeedSourceReader`)

Each kind is read by every timestamp that can change its card, so a change is judged within one cycle:
Project `publishedAt|updatedAt`; milestone/task `completedAt|updatedAt` (CompleteAsync does not bump
`updatedAt`); funding, opportunity, event `updatedAt`; opportunity updates/comments their own `createdAt`
OR the opportunity's `updatedAt` (opening or re-drafting it changes whether they may show); the rest
`createdAt`/`joinedAt`. The look-back (10 min) must cover at least two cycles so a slow commit is seen.

**High-water mark, not a fixed window.** `FeedProjectorWatermark` records, PER KIND, when the last cycle that
read and applied that kind began. A cycle reads each kind from `min(lastReadAt - margin, now - LookBack)`, the
margin being `LookBack` itself (a row stamped just before the last read began but committed after it is as late
as anything a normal cycle tolerates). In steady state that is the old `now - LookBack`; after a stall (database
unreachable, lock held elsewhere, host paused) longer than `LookBack`, the window stretches back to the last good
read, so rows committed during the stall are projected instead of silently skipped. The mark advances only after
the apply finishes, and only for the kinds whose read succeeded, so a kind that keeps failing keeps its own
window open and catches up the cycle it reads again (per kind, not one global mark, or a broken kind would be
skipped past while the others advanced).

**Restart behaviour.** The mark lives in memory on `FeedProjectorHostedService` (the cycle is Scoped, so it
cannot hold it). A fresh process has no mark and reads `now - LookBack`: rows committed while the projector was
DOWN for longer than `LookBack` are not projected by the timer. That is the same gap the fixed window always
had at startup; a normal redeploy overlaps or restarts within `LookBack` and loses nothing. The safety nets:
the first cycle after start is a full sweep (removals are always caught), and after any outage longer than
`LookBack` - or when the projector is first enabled on a database - run `POST /api/admin/feed/backfill`
(dry run first). Persisting the mark would close the gap; it needs a table and was not worth one for MVP.
A second instance keeps its own mark; it only ever reads MORE (its mark is older), never less.

**Failure isolation.** A read is one kind at a time (`IFeedSourceReader.ReadChangedSinceAsync(kind, ...)`); a kind
whose read throws is logged at Error, counted (`FeedProjectorRun.SourceReadsFailed`) and skipped while every other
kind goes ahead. In the sweep, an unreadable kind's cards are LEFT ALONE - a failed read is never evidence of a
deletion. Each card's rule evaluation, insert, re-audience and removal is likewise isolated (`CardsFailed`); a
removal batch that throws is retried one envelope at a time. A card that fails on its own does not hold its
kind's mark back (a poison row would otherwise widen that kind's window forever): it is retried every cycle while
its source is inside `now - LookBack`, then only by a backfill, and every failure is logged with its key.
Cancellation is never swallowed.

**Stored-card lookup.** `FindStoredAsync` issues one query per kind with `sourceType = <kind> AND sourceId = ANY(...)`
(`FeedProjectionRules.IsEnvelopeOf`): an equality on the leading column is what lets Postgres seek the
`(sourceType, sourceId)` unique index; `sourceType IS NOT NULL AND sourceId IN (...)` could not.

**Later, additive migration (not in Phase 1):** the window predicates above are timestamp ranges on the
SOURCE tables (`ProjectUpdate.createdAt`, `ProjectTask.completedAt|updatedAt`, `Opportunity.updatedAt`, ...), none
of which is indexed, so every cycle scans those tables. Fine at MVP sizes; add per-table timestamp indexes
(DBML first, additive, `CREATE INDEX CONCURRENTLY` on prod) when a cycle's read time shows up in the logs.

## Cycle, sweep, backfill

- **Cycle (~5 s):** sources in the window -> insert missing envelopes; re-judge the envelope each source
  already has (`Retain`): retract it, restore it, move it to the source's current audience, or re-tag it from
  the source's edited copy. An event made INVITE_ONLY loses its card on the next cycle, not the next sweep.
- **Moved targets:** the judge also compares the stored card's targets with `FeedProjectionRules.TargetsOf(source)`
  (the one function `Enter` builds targets from, so they cannot disagree). Targets decide who may see a card - a
  DRAFT project hides its cards - so a card still pointing at the old rows is wrong about its audience: it is
  removed and re-inserted pointing at the new ones, in one pass (removals apply before inserts, so the
  replacement never collides with the card it replaces). If the source no longer earns entry (`Enter` is null,
  e.g. a closed opportunity that moved), the card is only removed - privacy over history. No service moves an
  event or opportunity today; this guards operator repairs and any later "move" feature.
- **Sweep (hourly, full table):** a deleted source leaves no row to read, so the sweep starts from the
  envelope side and reconciles EVERY envelope, whatever its age, against its current source - a 48 h
  "recent" filter used to gate this (a security review's finding: a source that outlived the window and
  only later lost its target or its eligibility - a deleted comment, an opportunity re-drafted, an event
  made INVITE_ONLY - never got reconsidered). The scan reads envelope ids in `Feed:Projector:SweepBatchSize`
  batches (default 500, keyset-ordered by `id`, kept in memory so the batch boundary needs no translatable
  SQL ordering on a string column); each batch's wide read, source lookup and eventual delete stays bounded
  to that size, however large the table. Plus ANY envelope (any age) whose defining target FK is NULL
  (`HasLostItsTarget`; the FKs are SET NULL) is still found in one pass, unbatched, same as before.
  **Lock:** the single session advisory lock (`FeedEnvelopeStore.RunnerLockKey`) stays held for the whole
  sweep, batches included, rather than being released and re-acquired between batches or capped to a few
  batches per tick behind a persisted cursor. Advisory locks are cooperative - they block only another
  caller of `pg_try_advisory_lock` on this exact key, never ordinary table reads or writes - and the only
  other callers are the hosted service's own next tick (already serialized; it cannot race itself) and the
  admin backfill endpoint, which already answers a losing `TryAcquireRunnerLockAsync` with 409. A
  per-tick-capped cursor was rejected: `FeedProjectorCycle` is registered `Scoped` (a fresh instance per
  tick, see `FeedProjectorRegistration`), so a cursor would need new persisted state, and capping the work
  per tick would mean a given hourly sweep no longer fully reconciles the table - it would just move the
  staleness window from "> 48 h" to "> table_size / batch_size hours", not close it.
- **Backfill:** the same pass with no window (`BackfillAsync`), via `POST /api/admin/feed/backfill`.
  `dryRun` defaults to TRUE; the dry run plans without the lock and returns what it would write.
- **Single runner:** a Postgres session advisory lock (`FeedEnvelopeStore.RunnerLockKey`). A pass that
  cannot take it returns `RunnerBusy` and writes nothing; the admin endpoint answers 409.
- **Idempotency:** a pre-read of existing keys, then one insert per envelope; a 23505 on
  `(sourceType, sourceId)` is `AlreadyProjected`, never an error. A 23503 (author or target deleted
  mid-pass) is `TargetGone` and skipped.

## Configuration

`Feed:Projector:*` (env `Feed__Projector__Enabled`, ...), read by `FeedProjectorOptions.FromConfiguration`:
`Enabled` is OFF unless set `true`, in EVERY environment including Development (review H1: the dev compose runs
`ASPNETCORE_ENVIRONMENT=Development` with `env_file: .env`, whose `DATABASE_URL` points at the shared Railway
database, so a Development default turned any laptop into the shared database's feed writer - and the first
cycle sweeps, i.e. hard-deletes). The local stack (`.omc/scripts/local-stack.ps1`, local DB on 5433) sets it
explicitly. `IntervalSeconds` (5), `LookBackMinutes` (10), `SweepIntervalMinutes` (60), `SweepBatchSize` (500,
the sweep's full-table reconciliation batch; see Â§Cycle, sweep, backfill), `ScoreIntervalMinutes` (5, the quality
pass; see Â§Quality score).

**A malformed value never stops the API** (owner decision, review M5): `AddFeedProjector` uses
`TryFromConfiguration`; on a bad value the projector stays OFF (whatever `Enabled` says - a half-read
configuration is not one to run) and `FeedProjectorMisconfiguredAlarm` logs the reason at Critical when the host
starts. Payments and sign-in live in the same process, so a feed typo must not take them down. The cycle and
stores are registered regardless, so the admin backfill works with the timer off.

## Retraction (Phase 2, precondition SR-03-P2-PRE)

Withdrawal is a state, not a delete. `Post.retractedAt` (migration `20261031000000_feed_retraction_and_hashtags`):

- `FeedProjectorCycle.Plan.Judge` order matters: **moved targets first** (remove + re-insert, unchanged from
  Phase 1 - a card re-homed to a different audience must not carry replies written for the old one), **then**
  `Retain(source) == null` -> retract (only if not already retracted, so a steady state writes nothing), **then**
  a retracted card whose source earns one again -> restore (`RestoreAsync`: `retractedAt = NULL` and the current
  audience, one statement). `createdAt` is never touched, so a restored card is not bumped as new. Retain, not
  Enter, decides restore: Retain is "may a stored card stay", and a retracted card is a stored card.
- **Hard delete only when the source row is gone** (sweep: `ReadByIdsAsync` misses it, or `HasLostItsTarget`).
- **Reads:** `PostVisibilityPolicy.VisibleTo` (Domain) carries `retractedAt == null` in both its branches, and every
  read seam composes it (`PostReadFilters.ReadableBy`), so detail, comments, like, reply, share and bookmark all
  answer a retracted card with the same NotFound as a missing post - author included. `IsPubliclyVisible` (the
  legacy viewer-less reads) is compiled from the same expression.

## Hashtags (owner direction 2026-10-31: light, copy-driven metadata)

`Post.hashtags text[] NOT NULL DEFAULT '{}'` + GIN index. `Hashtags.Extract`: NFKC, then
`(?<![\p{L}\p{N}\p{M}_/&#-])#([\p{L}\p{N}\p{M}_-]{2,40})(?![\p{L}\p{N}\p{M}_-])`, lowercased, ends trimmed of `-`/`_`,
deduped, first-seen order, at most 10. The look-behind is what keeps `example.com/#anchor`, `page#frag`, `&#39;` and
`##x` out; a markdown heading (`# Title`) never matches because a space is not a tag character. `\p{M}` is added to
the owner's class so Devanagari/Thai words are not cut at a vowel sign; NFKC has already composed every mark that
can be. A run longer than 40 is not truncated into a tag - it is not a tag.

- **Written by:** `PostService.CreateAsync/UpdateAsync` (title + content) and the projector
  (`FeedProjectionRules.HashtagsOf(source)` over `FeedSource.Copy`: project title/summary/description, update
  title/content, comment content, opportunity/event/guild descriptions, milestone/task title+description). `Judge`
  re-tags a stored card when its source's copy changed. Copy edits to sources without `updatedAt`
  (ProjectUpdate, GuildUpdate, comments) are seen by the hourly sweep, not the 5 s window.
- **Canonical layer, not a taxonomy** (`FeedTopicCanon`): a tag resolves to an existing `TaxonomyTerm` by slug or
  label in any of `_`/`-`/joined spellings (`#food-and-drink`, `#foodbeverage` -> SECTOR FOOD_BEVERAGE); on a shared
  spelling SECTOR > SKILL > PROJECT_TYPE (RESEARCH is both a sector and a project type). A SKILL also stands for its
  parent SECTOR. Anything else stays a free-form topic (`tag:x`) and still matches itself. **No aliases table** -
  revisit when two spellings of one subject both trend (e.g. `#permaculture` and `#permaculture-design` each in the
  top tags of a week); then add `TaxonomyTerm` rows or an alias column, not code.
- **Known follow-up, no change yet: confusable scripts.** NFKC does not fold look-alikes across scripts, so `#Ñafe`
  with a Cyrillic `Ñ` is a different tag from `#cafe`. Harmless for privacy (a tag scope still re-applies visibility)
  but it can split or spoof a topic. Trigger: a spoofed tag reported, or a mixed-script tag in the weekly top tags;
  then reject mixed-script tags (Unicode TR39 "single script" check) at extraction.

## Quality score

Stored in `Post.trendingScore` (`trendingAt` = when), viewer-independent, recomputed by `FeedQualityPass` every
`ScoreIntervalMinutes` under the projector's runner lock (same advisory-lock pattern; the hosted loop runs it after
the cycle in its own scope) and after an executed backfill.

**Capped-reply log-engagement score:** `Q = 1 + ln(1 + A + 0.5*min(R, A) + 2*S + 1.5*B)`, where every signal
counts **distinct accounts other than the post's author**, read from the rows (`FeedReadStore.ReadQualitySignalsAsync`):
A = people who liked it, R = people who replied (on the card, or in a DISCUSSION card's native thread - one person
counts once across both), S = people who shared it, B = people who bookmarked it. Why each term:

- **Distinct non-author people, never counters** (review HIGH-1). `ShareAsync` adds a row and bumps `sharesCount` on
  every call (no unique index), and an author can like, reply to and bookmark their own post. Counting rows or counters
  would let one account share its own post fifty times and climb; counting distinct others means the most one person
  can contribute to anyone's post is one of each signal, and nothing to their own. In particular the author's
  self-like never unlocks `min(R, A)` for their own replies. A unique `(postId, userId)` on `PostShare` is NOT added:
  sharing to two different projects is a legitimate second row, and live data may already hold duplicates (a cleanup
  step this additive migration does not take); the distinct count makes it unnecessary for ranking.
- **Replies capped by approvals.** Reply volume is what a flame war produces; approvals are what a good thread
  earns. `min(R, A)` means a reply only counts while someone has vouched for the post, and at half weight.
- **Shares (2) > bookmarks (1.5) > likes (1).** Passing a card on and saving it for later are deliberate, costly
  endorsements; a like is cheap. All are explicit, positive, viewer-initiated acts.
- **ln damping + a floor of 1.** A runaway card cannot bury everything else for days, and a fresh card with no
  engagement still ranks on recency and affinity (an unscored row - stored 0 - also ranks at 1).
- **FORBIDDEN, by construction:** views, dwell time and negative reactions. `FeedQualitySignals` has no field for
  them, so no caller can feed them in (`viewsCount` is still counted by `PostService`; nothing ranks on it).

- **Time-free** (review L2). Novelty fades with time, so it lives in the ranker (read time), not in Q: a stored
  score with a time term would change for every recent post every pass, rewriting rows on an indexed column
  (`trendingScore`), which defeats Postgres HOT updates. Q changes only when engagement does.

The pass reads every live post id, then signals in `SweepBatchSize` batches, and writes only rows whose score moved.

## Ranking (`FeedRanking`, pure; table-driven `FeedRankingTests`)

`score = max(Q, 1) x decay x affinity x novelty`:

- **decay** = `0.5^(age / 48h)` against the cursor's pinned `asOf` (a card dated after asOf counts as new).
- **affinity** = 1 + project link (team or follow, +2) + guild link (+1.5) + followed author (+1) + one interest
  match, only when there is no project/guild link: a specific tag topic (skill / project type / free tag, +0.75) >
  a sector reached through a tag (+0.5) > a sector reached through the card's project (+0.5). The viewer's
  interests: tags on the posts behind their latest 200 engagements - written, liked or replied to, tagged or not
  (three index range reads on `Post(authorId, createdAt)`, `PostLike(userId, createdAt)`,
  `PostComment(authorId, createdAt)`, merged by when they engaged; review MED-2/MED-B, see Infrastructure/Feed/AGENTS.md);
  sectors of projects they follow, created or work on; their `UserSkill` names - all through the canon.
  Own posts carry "Your activity", no boost.
- **novelty** = 1 + 0.5 x freshness for every reader when the card's project is new, + 0.5 x freshness more when it
  is in one of the viewer's sectors ("New in Construction" for people in construction); freshness = 1 the day the
  project opened, fading linearly to 0 over 14 days (`FeedRanking.Freshness`).
- **Diversity per page** (`SelectPage`, greedy in rank order): home <= 2 per subject (project, else guild,
  opportunity, event, else author) and <= 3 per author; every 5th slot prefers a **discovery** card - no follow,
  team or author link and no interest match (tag or sector). A discovery slot with no discovery card left is filled
  by the next best card, never left empty. **Caps relax only when the feed is exhausted** (nothing visible left below
  the window, review MED-1). A window at its 150-card cap that still cannot fill a page under the caps - one very
  busy subject - returns a SHORT page instead; the next page continues the same window, so the scroll still ends
  only when everything visible has been served.
  - **Client contract (accepted, review MED-C):** keep fetching while `nextCursor` is non-null, even when a page is
    short - or holds 2 cards. A short page means "the caps held", never "the end"; only `nextCursor: null` ends the
    scroll. One busy subject therefore yields short capped pages until its window is spent.
  - **Revisit trigger:** a subject regularly posts more than ~150 cards per 48 h (one window's worth per half-life);
    then add a diversity probe below `Floor` (read a few cards from older, other subjects to fill the short page)
    rather than relaxing the caps.

## Paging (`FeedService`, `FeedCursor`)

Per scope (owner addenda 2-3):

| scope                        | order                                  | caps                | discovery      |
| ---------------------------- | -------------------------------------- | ------------------- | -------------- |
| home                         | ranked windows                         | 2/subject, 3/author | every 5th slot |
| `tag:{tag}`                  | ranked windows                         | 3/author only       | none           |
| `project:{id}`, `guild:{id}` | newest first, keyset `(createdAt, id)` | none                | none           |

**One `PolicyFor` arm per row (Phase 3, Q1).** Phase 2 shipped two arms (home / everything else), so project and
guild shared the tag's author cap; it never bit only because the recency path did not read the policy. Now both
paging modes read it: `RecencyPageAsync` places each batch through `FeedRanking.SelectPage` with its scope's arm. With
no caps that keeps every row in order; a cap added to the project/guild arm would thin a one-writer project AND skip the
thinned rows (the keyset moves past the whole batch) - `AProjectsOwnFeed_ServesAllSixOfOneWritersPosts_...` fails
first.

A tag naming a SECTOR term also matches cards whose project carries that sector (untagged updates on a
CONSTRUCTION project are `#construction`); visibility is re-applied identically in every mode.

**Ranked windows.** Ranking all candidates per request is unbounded; ranking a fixed recency window is not. The
cursor pins `asOf` (so decay cannot reshuffle) and an open window `[Floor, Top)` in `(createdAt desc, id desc)`
keyset order, plus 48-bit fingerprints of the window's cards already served. Each page re-reads the window under the
viewer's visibility, ranks what is unserved, fills a page; a page that cannot fill under the caps opens the next
60-card chunk (window cap 150; a re-read takes at most 210 rows). When a window is spent, `Top` drops to `Floor` and
the served set empties, so the cursor does not grow with scroll depth: at most ~2.5-3.4 KB, bounded by
`FeedCursor.MaxServed` (256 six-byte fingerprints, base64 inside base64url JSON) and the 4096-character decode cap.
An issued cursor holds at most 210 fingerprints; only a hand-made one can exceed 256, and then the served set is cut
back to the fingerprints of rows still in the window (`IntersectWith`), so the next cursor is again decodable and
nothing unserved is skipped (exercised by the forged-cursor case in `FeedReadFlowTests`). **No "caught up" end:** after the followed cards in a
window come its discovery cards, then the next (older) window; `nextCursor` is null only when nothing visible is left.
Trade-off: ranking is exact within a window; across windows recency wins, which a 48 h half-life makes close to
the global order unless more than ~150 cards land per half-life (then a followed card older than the window waits for
its window). Trigger to revisit: a materialised per-viewer candidate list once volume crosses that.

**Two accepted skip cases** (review L1). A card is never shown twice and never shown to someone who may not see it;
in exactly these two cases a visible card can be skipped for the rest of one scroll (a fresh scroll shows it):

1. **More than 210 visible rows inside an open window.** The window's re-read is capped at 210 rows. Rows can join an
   open window after it was sized - the viewer joins a busy project mid-scroll (its members-only cards become
   visible), or the projector inserts envelopes dated inside the window (a backfill). Rows past the 210th are not
   read, so when the window is spent they fall behind `Top` unserved.
2. **A transient hydration failure.** A card whose source kind cannot be read for one page (`CurrentSourcesAsync`
   logs and fails closed) is treated like a vanished card: fingerprinted as served so the page can refill and the
   cursor move on. If the read recovers, that card is not offered again in this scroll.

Both trade a rare skip for never stalling or repeating; neither can reveal anything.

**A cursor can only skip, never reveal.** It is unsigned on purpose: every read composes `PostReadFilters.ReadableBy`
(audience + draft project + retraction) and the scope filter; a forged window just selects a range of what the viewer
may see, a forged served set hides cards, a future `asOf` is clamped to now, and a cursor whose scope or mode differs
from the request is refused (400). A scoped project the viewer cannot see answers 404 exactly like a missing one.

## Cards (`FeedCardDto`) and defence in depth

Hydration re-reads the page's posts through the read gate, then for every envelope reads its source
(`IFeedSourceReader.ReadByIdsAsync`) and drops the card if the source is gone, `Retain(source)` differs from the
stored audience (fail closed: the next cycle will move it), or `TargetsOf(source)` differs - the second of two checks
on the projector's invariant, so a reader never sees a card the sweep has not reached yet. Dropped cards are skipped
and the page refilled; the scroll does not end. A source kind whose read throws drops its cards for that page only.

- **Body**: a person's post shows its content; an envelope shows its source's live `Body` (updates, comments) when a
  person wrote it, else the envelope's system sentence (`BodyIsUserWritten` says which).
- **Funding**: `Funding.Percent` from the envelope's `{"percent":N}` - never an amount, never a backer; the project
  summary on a card carries no funding fields.
- **Opportunity** (`FeedLinkDto`): `id`, `title` and `slug` - the opportunity page resolves by slug, so an id-only
  Apply link 404s (Phase 3). Every card with an opportunity carries it (`OPPORTUNITY_*` and an opportunity's DISCUSSION).
- **Viewer** (`isMember`, `isFollowing`, `canClaim`): computed server-side; Phase 3 picks the primary action from
  it, never from reason text. `canClaim` is true only on a HELP_WANTED card the viewer may pick up in one tap
  (Â§Help wanted).
- **Counters** (`Counters.Likes/Replies/Shares`) are the RAW post counters, for display only. Ranking ignores them
  (distinct non-author people, Â§Quality score), but a card its author shared 50 times DISPLAYS 50 shares. Phase 3
  must not present them as a quality signal; see Â§Deferred for the fix trigger.
- **Reasons**: stable `kind` + rendered `text` with live names (`FeedReasonText`).

## Help wanted (Phase 3, lane K2)

A HELP_WANTED card is a **person's post**, not an envelope: `sourceType` NULL, `taskId` set (unique, CHECK HELP_WANTED
only; written by `PostService`, lane K1). Every read path takes it exactly like a POST - candidates, ranking, caps,
scopes, the tag and sector match, the quality signals (type-agnostic) and the body (the asker's own words). Hydration
adds one batched read, `IFeedReadStore.ReadHelpTasksAsync` (task row + assignee name + `EXISTS TaskCommerceAgreement`),
and the card's `task` and `viewer.canClaim` come from it.

**Dropped at hydration, page refilled** (the same path as a vanished envelope; the scroll goes on):

- `taskId` is NULL - the task was deleted (`Post_taskId_fkey` is ON DELETE SET NULL, so the asker's words survive);
- the task row is missing, or its read threw (fail closed, this page only);
- the task is not on the card's own project. The read gate has already checked the post's audience and THAT project's
  visibility, so requiring the task there is what keeps a task's assignee from reaching anyone who may not see its
  project: the card is never more visible than its source.

The whole rule lives in one place, `FeedService.HelpTaskOf`, at hydration. Hydration must check anyway (a task can be
deleted between the window read and the hydrate), so a second, SQL copy of the orphan filter in the candidate query
would be a second statement of the rule to drift. Cost: an orphaned ask is ranked and dropped once per scroll (it is
fingerprinted as served, so never twice in one). Trigger to revisit: orphaned asks in the hundreds - then add
`type <> HELP_WANTED OR taskId IS NOT NULL` to `Visible`, or have the task delete path remove its ask.

| task facts                | `task.state` | `assigneeName`          |
| ------------------------- | ------------ | ----------------------- |
| `status = COMPLETED`      | `DONE`       | assignee's name, if any |
| assigned, not COMPLETED   | `PICKED_UP`  | assignee's name         |
| unassigned, not COMPLETED | `OPEN`       | null                    |

`task.paid` = `equityReward > 0`.

**`canClaim` = `TaskClaimRule.CanClaimInPlace(facts, viewer âˆˆ MemberProjects(task.projectId))`** - the one rule the
claim write (K1's conditional UPDATE) also enforces, so a card never offers "Pick up task" on a task the claim then
refuses (see `Application/Tasks/AGENTS.md`). Membership is the TASK's project (creator or ProjectMember, as
`TasksController.Assign` checks it), never a guild. A paid task is never claimable in place: the card routes to the
task page, whose readiness check runs before the claim. Reasons still tell a teammate (`ProjectTeam`, "Because you're
on the P team") from a follower (`FollowedProject`, "Because you follow P"); the client renders its own fragment
from the kind.

**Never on the reader's own ask** (walkthrough W-L1, a product default the owner may reverse): `canClaim` also
requires `card author != viewer` (`FeedService.RelationOf`). This is a card-level choice only - `TaskClaimRule` is
unchanged, so the claim route still lets an asker take their own task from the task page, and picking up your own
ask already notifies nobody. Proof: `FeedReadFlowTests.TheAsker_IsNotOfferedThePickUpOnTheirOwnAsk_WhileATeammateStillIs`
(real PG, home and project scope).

## Deferred (with the trigger to revisit)

- **Project follow has no write path** (only guild and user follows have services). The feed reads `ProjectFollow`;
  until an endpoint writes it, project affinity comes from team membership. Trigger: Phase 3 "Follow" button.
- **Full-pass quality scoring** reads every live post each interval (writes only scores that moved). Trigger:
  > ~50k posts or a pass > 10 s in the logs - then score only posts with engagement rows since the last pass.
- **Card counters are raw** (`likesCount`, `sharesCount` shown on the card). Ranking ignores them (distinct people
  only), but a self-shared card still displays an inflated share count. Trigger: Phase 3 shows share counts; then
  show distinct sharers or dedupe `ShareAsync` per (post, person, destination).
- **Tag scope with a sector match** ORs a join condition with the GIN containment, so Postgres cannot use the index
  alone. Trigger: tag-scope latency in the logs; then denormalise the project's sectors onto envelopes' hashtags.

## S2 + S1: one card per object (projector folding, activity, subject backfill)

Supersedes §Mapping wherever they differ: a milestone, a funding mark and a joined member are no longer cards, a task
is a card from the day it exists, and proposals, products and members are carded. Ranking and reads are the S4 lane's;
this section is what the projector WRITES.

### Identity

A card is identified by `(subjectKind, subjectId)`. The five kinds that already had a source type keep it as a second
key (PROJECT, TASK = `PROJECT_TASK`, GUILD, OPPORTUNITY, EVENT), so a legacy card is found by either. **MEMBER, PROPOSAL
and PRODUCT have no `FeedSourceType`** (a new value is a Postgres enum migration, and none ships here): their cards have
`sourceType`/`sourceId` NULL and are found by subject only. Everywhere the store used to guard on `sourceType != null`
("never touch a person's post") it now guards on `FeedProjectionRules.IsProjectorCard` = `sourceType != null OR
subjectKind NOT IN (NULL, NOTE)`. Updates, guild updates and root comments stay `NOTE` cards (`subjectKind = NOTE`,
no `subjectId`) pointing at their project/guild through the usual targets.

Until the partial unique index ships, one-card-per-object is enforced in `FeedEnvelopeStore` (`.Activity.cs`): insert,
fold, adopt and backfill all run in one transaction under
`pg_advisory_xact_lock(hashtextextended('feed-subject:KIND:ID', 0))` (`FeedEnvelopeStore.SubjectLockText`; the publish lane
takes the same lock), look the subject up, then write. The projector's runner lock is a different, session-level lock; the
subject lock is what keeps the projector, the publish lane, the backfill and a second instance from creating two cards.

### States and what moves them

| kind        | own state (`activityState`)                                                                                                         | events folded onto the card (`FeedActivity.kind`)                                                                                          |
| ----------- | ----------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------ |
| PROJECT     | `PUBLISHED` (fixed)                                                                                                                 | `MILESTONE` (`MILESTONE_COMPLETED`), `FUNDING` (`FUNDING_25/50/75/100`, highest mark only), `MEMBER_JOINED` (every member but the founder) |
| GUILD       | `FOUNDED` (fixed)                                                                                                                   | `MEMBER_JOINED` (not the owner), `PROJECT_ADDED` (a published project with `assignedGuildId`)                                              |
| TASK        | `OPEN`, `CLAIMED` (assignee or IN_PROGRESS), `IN_REVIEW`, `COMPLETED`, `REOPENED` (COMPLETED to OPEN, once; it then counts as open) | `HELP_REQUESTED` (no state change)                                                                                                         |
| OPPORTUNITY | `OPEN` (OPEN/IN_REVIEW), `FILLED`, `CLOSED` (CLOSED/CANCELLED); DRAFT has no card                                                   | -                                                                                                                                          |
| EVENT       | `SCHEDULED`, `LIVE`, `ENDED`; DRAFT, CANCELLED, INVITE_ONLY retract                                                                 | -                                                                                                                                          |
| PROPOSAL    | `OPENED` (ACTIVE), `PASSED`, `REJECTED`, `EXECUTED`, `EXPIRED`; DRAFT/CANCELLED have no card                                        | -                                                                                                                                          |
| PRODUCT     | `LISTED`, `UNLISTED`                                                                                                                | `UPDATED` (an edit after the first minute; no state change)                                                                                |
| MEMBER      | `JOINED`                                                                                                                            | -                                                                                                                                          |

`TASK` cards keep `PostType.TASK_COMPLETED` (no enum value may be added): read `subjectKind` and `activityState`, never the
type, to know what a task card says. A project's and a guild's own state never moves, so the cycle does not compare it
(what their card's state shows later is the newest folded event).

A cycle compares each source with its card (`PlanSourcesAsync`, `Plan.Judge`, `KeepSubjectCurrent`): no state yet means
**adopt** (a card written before subjects: subject, state, snapshot, `lastActivityAt = coalesce(.., createdAt)`; no activity,
because its history is unknown); a changed state is a `STATE` activity; a changed title or number is a fresh `snapshot` (the
store keeps the `state` key). The sweep does the same for every card.

### Activity, keys, bumping

`sourceKey = {SUBJECT}:{id}:{state}[:{discriminator}]`, unique and deterministic:

- own state changes: the discriminator is the event's unix second (`FeedActivityKeys.State`), so claim, reopen, claim again are three rows;
- folded history: the source row id (`PROJECT:p:MILESTONE_COMPLETED:{milestoneId}`, `PROJECT:p:MEMBER_JOINED:{projectMemberId}`,
  `GUILD:g:PROJECT_ADDED:{projectId}`, `TASK:t:HELP_REQUESTED:{helpPostId}`), or nothing for a funding mark (`PROJECT:p:FUNDING_50`).

The legacy backfill uses the same keys, so the projector and the backfill fold one event once, in either order
(`TheBackfillAndTheProjector_FoldTheSameEventOnce`).

`ApplyActivityAsync` (one transaction, subject lock): no card is `NoCard` (deferred, retried while the source is in the window);
an existing `sourceKey`, or a state-guarded write for a state the card already shows, is `AlreadyApplied`; otherwise it inserts
the row, `activityCount++`, sets the state (and the snapshot's `state`), re-credits the author when the write says so (finished
work credits whoever did it) and advances `lastActivityAt` **only if the event is at least `Feed:BumpCooldown` after the last bump
(default 6 h; a TimeSpan such as `06:00:00`, or whole hours), and never backwards** (`FeedBump.Next`). The time compared is the
EVENT's time, clamped to now, not the wall clock: a backfill of old history sorts by its own dates and cannot flood the top. Four
layers keep re-reading a transition idempotent: the Judge's state compare, the store's state guard, the `sourceKey` pre-check
and the unique index (a lost race is `AlreadyApplied`).

Apply order in a cycle: removals, retractions, restores, re-audiences, re-tags, adoptions, snapshots, inserts (a card's first
activity is written with it), then folds oldest-first, then help absorption.

### Help requests

`Post.taskId` is unique, so a task has at most one HELP_WANTED post. The task source carries it (`HelpPostId`, only while it is
PUBLIC and live); the cycle writes `HELP_REQUESTED` on the task's card and then `AbsorbHelpRequestAsync` retracts the person's post
(never deletes: the words stay in the row, reachable through the id in the `sourceKey`). A team-only ask is NOT folded: a public
card must not reveal it, so it stays its own member-audience card. **For the read lane:** "asking for help" on a task card is a
live `HELP_REQUESTED` activity on a task that is not `COMPLETED`; `canClaim` comes from the task card, not from a HELP_WANTED post.

### MEMBER cards (eligibility, audience)

`FeedProjectionRules.IsEligibleMember` (`FeedProjectionRules.Members.cs`): `User.emailVerified IS NOT NULL` (stamped when sign-in
completes: Google at account creation, email sign-in when the link is used) AND a non-blank `name`. The schema has no
deactivation, suspension or profile-visibility column, so those two are the only signals: clearing either retracts the card (same
row; it returns on re-verification). One card per user (subject `MEMBER:{userId}`), authored by that user, PostType
`MEMBER_JOINED`, `createdAt = lastActivityAt = account creation`. Snapshot: `name`, `image`, `headline` only (the first line of
`bio`, 120 characters; there is no headline column). Existing users get their card on the projector backfill, dated at their
account, so the community's history sorts low. **Audience:** `PostVisibility` has no "signed-in members" value (a new value is an
enum migration), so the card is PUBLIC and `PostVisibilityPolicy.VisibleTo(null)` (the anonymous branch of the read gate, Domain)
additionally requires `subjectKind <> MEMBER`: every signed-in viewer reads it, a viewer with no identity never does. This is the
one edit outside the owned files and needs the visibility check.

### PROPOSAL and PRODUCT visibility

- Proposal: copies `GovernanceService.VisibleProposals` (Services/AGENTS.md §Governance visibility): visible when its project is
  visible, and a DRAFT proposal only to its author and managers. There is no "members only" proposal kind, so non-DRAFT,
  non-CANCELLED proposals get a PUBLIC card with `projectId` as target (a draft project's proposals are hidden from strangers by
  `OnAVisibleProject`); DRAFT proposals have no card.
- Product: `ProductService` reads have no viewer rule at all, so the card is PUBLIC with the product's project as target (never
  wider than the page; a draft project's products stay with its team). `isActive = false` keeps the card, saying `UNLISTED`.
  There is no stock column, so "sold out" is unlisting.

### Reading the new kinds

`IFeedSourceReader.ReadSubjectsChangedSinceAsync` / `ReadSubjectsByIdsAsync` read `MemberSource`, `ProposalSource` and
`ProductSource`; `FeedProjectionRules.Retain/TargetsOf(FeedSubjectSource)` are the hydration checks, as for the other kinds.
`FeedProjectorWatermark` keeps a per-kind mark for them too.

### S1: subject backfill (`FeedSubjectBackfill`, `POST /api/admin/feed/backfill-subjects?dryRun=`)

Policies `AdminApiKey` + `ActorAdministrator` (class-level, so every admin feed action; a signed non-admin holding the key is 403); a dry run is the default; the runner lock guards an executed run (409
while a cycle is in flight). It plans in memory over every post with no subject and writes in 200-item batches, one transaction each:

1. An object's oldest legacy card becomes canonical: it gets the subject, a state by its type (launch = PUBLISHED, task = COMPLETED,
   opportunity = OPEN, guild = FOUNDED, event = SCHEDULED; the projector corrects it next cycle) and a `{title}` snapshot.
2. Every other legacy card of that object (milestone, funding mark, member joined, a person's help request on the task) becomes a
   `FeedActivity` row with the projector's key, is retracted (`retractedAt`, never deleted) and gets `subjectKind = NOTE` (the
   unique index does not look at `retractedAt`, so it must never see two cards). Activities replay oldest-first through the same
   cooldown bump.
   **Folding never widens who can read a card's text:** a legacy card is folded only if it is PUBLIC (every canonical card
   it folds into is), and a help request only if it is also not retracted. A narrower card (a team-only ask) stays its own
   card, marked `NOTE` with its own audience, and is counted as `Kept` in the report.
3. Everything else (written posts, updates, comments) becomes `NOTE` with `lastActivityAt = coalesce(lastActivityAt, createdAt)`.
4. A further card of an object with NO canonical card is `Unresolved`: left untouched and counted (the projector retracts it, and
   folds its history from the source rows on the projector backfill).

A second run finds no post without a subject and writes nothing. **Before the unique index ships**, run the projector backfill,
then this, then prove both of these are empty and zero (`FeedSubjectBackfillPrecheck`):

```sql
SELECT "subjectKind", "subjectId", count(*) AS cards FROM "Post" WHERE "subjectKind" <> 'NOTE' GROUP BY "subjectKind", "subjectId" HAVING count(*) > 1;
SELECT count(*) FROM "Post" WHERE "subjectKind" IS NULL;   -- only Unresolved children may remain
```

### Accepted limits (with the trigger to revisit)

- **A child event seen before its parent has a card waits for the window** (a milestone completed while the project was a draft
  folds only on a projector backfill). Trigger: draft-time history wanted at launch; then fold on the project's publish.
- **Funding records the highest mark only** (10% to 60% writes `FUNDING_50`, never `25`), as before.
- **Every task is a card**, not only ones asked for: a project with hundreds of backlog tasks adds hundreds of low-dated cards.
  Trigger: the feed shows task noise; then enter only unassigned, unblocked tasks.
- **An open task's `lastActivityAt` is its creation date**, so a backlog task never outranks recent work until it moves.
- **A guild's `PROJECT_ADDED` time is the project's `updatedAt` when first seen** (no assigned-at column).
- **A product edit is detected by `updatedAt` after the first minute**; there is no version column.

### Which guards must call the predicate (for the publish lane)

MEMBER, PROPOSAL and PRODUCT cards cannot carry a `sourceType` (no enum value without a migration), so every guard that
means "a row the system wrote" and tests `sourceType is not null` misses them: a user named as `authorId` (their own joined
card) could edit or delete it and would see it under "my posts". Use `FeedProjectionRules.IsProjectorWritten(post)` (in memory)
or the `FeedProjectionRules.IsProjectorCard` expression (in SQL) = `sourceType != null OR subjectKind NOT IN (NULL, NOTE)` in
`PostService`: `WrittenByAPerson`, `UpdateAsync`, `DeleteAsync`, the comment-as-owner guard and `GetByUserIdAsync`.

### Review round 2 (what changed and why)

- **Help requests stay their author's.** The projector does not delete or hand the ask to the card: it writes `HELP_REQUESTED`
  and marks the person's HELP_WANTED post `retractedAt = now` + `activityState = 'ABSORBED'`. Retraction keeps the feed to ONE card
  with no change to the shared read gate; the marker is what `TaskService` (the task DTO's `HelpWanted`) and `PostService.LoadVisibleAsync`
  (the author's own read, edit, withdraw) honour. The ask does not take the task's subject, so the future unique index never sees it.
  **The help state the ranker reads** is on the task card: `snapshot.helpWanted` (true while a public ask exists and the task is not
  COMPLETED) and the `HELP_REQUESTED` / `HELP_WITHDRAWN` activity rows (kind, actorId = the asker, sourceKey ends in the ask's post id).
  Withdrawing (deleting) the ask is noticed by the next cycle that reads the task (its window, or the hourly sweep): it writes
  `HELP_WITHDRAWN` (no bump) and the snapshot's `helpWanted` becomes false. Narrowing the ask's audience does the same. A manager can no
  longer remove an absorbed ask they did not write (the author path only); trigger to revisit: a stuck absorbed ask.
- **System-card guards** now use `FeedProjectionRules.IsProjectorWritten` in `PostService` (update, delete, discussion-reply) and
  `WrittenByAPerson` excludes every projector subject kind; the legacy `GetByUserIdAsync` goes through `VisibleTo` (so no retracted rows).
- **Ordered state.** A folded event moves `activityState` only if it is not older than the latest state-setting activity (and a lower
  FUNDING mark never replaces a higher one); the object's own state change always applies. `lastActivityAt` never moves back; a
  `HELP_WITHDRAWN` never bumps.
- **Subject sweep.** Cards with no source type (member, proposal, product) are re-checked against their source every
  `Feed:Projector:SubjectSweepIntervalMinutes` (default 5), without the full-table sweep. The reader's contract for the ranker: a deleted
  subject is an ABSENT row from `ReadSubjectsByIdsAsync`, an unreadable source THROWS; `MemberSource` carries `EmailVerified` + `Name`
  (eligibility), `ProposalSource` carries `Status` + `ProjectStatus` + `ProjectPublished`, `ProductSource` carries `IsActive` +
  `ProjectStatus` + `ProjectPublished`.
- **Backfill never replays a retracted legacy card** (a withdrawn milestone, a removed member): it gets its subject, stays retracted, is
  counted `Kept`.
- **Moderation sticks.** `FeedActivityKinds.Moderated` / `ModerationLifted`, rule `FeedModeration.IsModerated` (the latest MODERATED has no
  later MODERATION_LIFTED). `FeedEnvelopeStore.RestoreAsync` refuses a held card, so neither the cycle nor the sweep nor a backfill restores
  it, and the subject backfill folds nothing into it (counted as a conflict). The un-retract route belongs to the publish lane: it should
  write a `MODERATION_LIFTED` activity (occurredAt later than the MODERATED) and then clear `retractedAt`, or leave the clearing to the next
  cycle, which restores a card whose source still earns one.
- **No PUBLIC card while the parent project is unpublished or DRAFT** (the publish lane's rule): `FeedProjectionRules.Scoped` narrows a
  PUBLIC task, opportunity (with a project), event, proposal or product card to `PROJECT_MEMBERS`, and a project that is DRAFT has no card
  of its own (retracted); the cards widen again when the project publishes. The readers include the project's `updatedAt` in each window so
  the change is seen within a cycle. Milestone, funding and member activity are folded as before but land on a card the team alone can read
  while the project is a draft.
- **Owner decisions, unchanged:** every task of a non-draft project gets a public card (full visibility was asked for); member cards have no
  opt-out because `User` has no privacy field (owed if a privacy setting is ever added).

## S3 publish (`FeedPublishService`, `FeedItemsController`)

One write path: `POST /api/feed/items {subjectKind, subjectId?, content?, visibility?, ask?, projectId?, guildId?}`
(tRPC `feed.publish`) answers `200 {cardId, outcome, subjectKind, subjectId, audience}`; `outcome` is `Created`,
`Restored`, `Updated` or `Unchanged`. The author is the signed actor. Refusals: 400 malformed, 401, 403 (sees it, may not
share it), 404 (cannot see it - never reveals existence), 422 (no card possible now), 429 + `Retry-After`.

- **NOTE** writes a new post each time through `PostService.CreateAsync` (so `post.create` and `feed.publish` share one
  writer; both stamp `subjectKind = NOTE` and `lastActivityAt`). Optional `projectId`/`guildId` follow
  `PostsController.ActorMayPostToAsync` (member only) and `PostVisibilityPolicy.HasCoherentAudience`.
- **Object kinds** upsert the object's single card under the PROJECTOR's subject lock (`IFeedPublishLock.AcquireSubjectAsync`
  calls `FeedEnvelopeStore.LockSubjectAsync`, so there is one key and one card; the unique index ships after the backfill). Lookup order:
  oldest card stamped with the subject, else the projector's legacy envelope for that object (adopted by stamping the
  subject on it), else create. Duplicates are tolerated, never created. A new card is `type POST`, `sourceType` NULL.
- **Locks are taken author first, subject second, always**, so two publishers can never wait on each other. The author
  lock also makes the hourly count (check-then-act) race-free.
- **The words** are a `FeedActivity` of kind `SHARED` (`INTRODUCED` for a member) with the author's text in
  `FeedActivity.text` (max 2000 chars, `state` left null). **Read rule for `activity.latest[].text`:
  `FeedActivityText.Of(kind, text, state)` = `text`, else `state` when the kind is SHARED or INTRODUCED** (rows written
  before the column kept the words in `state`; every other kind's `state` is a code, never words, so it yields null).
  A MODERATED activity's reason is in `text` and must be excluded from `latest`.
  `sourceKey = shared:{kind}:{id}:{author}:{sha256[..16] of the words}:{cooldown window}`; an identical repeat by the same author inside
  `Feed:BumpCooldown` is a no-op (checked by query under the lock, with the unique key as the multi-instance backstop).
  Every new activity bumps `activityCount`; `lastActivityAt` moves at most once per cooldown (default 6 h).
- **Ask** (TASK only) leaves exactly the shape the projector leaves: a real HELP_WANTED post written through
  `PostService.CreateAsync` (membership, one-per-task and audience rules apply; the words go in it, or a default line),
  absorbed at once (`retractedAt` set, `activityState = ABSORBED`), a `HELP_REQUESTED` activity keyed
  `FeedActivityKeys.Child(task, HELP_REQUESTED, askPostId)` carrying the words in `text`, and `snapshot.helpWanted = true`
  on the task card (its `activityState` is untouched). If the card already has any `HELP_REQUESTED`, or the task already
  has an ask post, the call is `Unchanged`; the projector's next pass finds everything applied. (A postless flag would be
  withdrawn by the projector, which keys help state on the ask post.) A COMPLETED task is 422; non-members 403. A manager of
  the task's project may withdraw an absorbed ask they did not write through `DELETE /api/posts/{id}`
  (`PostService.LoadAbsorbedAskOfMyProjectAsync`, delete only); the projector then writes `HELP_WITHDRAWN`.
- **Audience** comes from the object, never the request: new cards use `FeedProjectionRules.Enter`, kept or restored cards
  `Retain` (PROJECT, OPPORTUNITY, EVENT, GUILD reuse them so they cannot drift), through `Scoped` for a private project. For
  an object kind the request's `visibility` is IGNORED (a member must not be able to make the object's only card private
  to themselves); only a NOTE keeps `visibility`. A card found wider than its object allows is narrowed on the next publish.
- **Limits**: `Feed:PublishPerHour` (20) counts the author's publishes that CHANGED something (created, restored,
  updated, an introduction edit, a note) in the last hour, from a durable audit row each one writes (`Activity`,
  entityType `FeedPublish`), so deleting a post or editing an introduction cannot refund or dodge it. `post.create` goes
  through `FeedPublishService.CreatePostAsync` (author lock + the same limit + the same audit row), so there is one enforcement
  point for both routes. `Feed:BumpCooldown` (`hh:mm:ss`, 06:00:00). No client idempotency header: `X-Idempotency-Key` is
  the money-route convention tied to the actor-assertion replay guard, so repeat-safety here is the sourceKey rule above.
- **Text hygiene**: every text input (note, words, reason, subject id) has NUL and the other C0 control characters (except
  newline, carriage return, tab) stripped before validation (`FeedText.StripControl`), so Postgres never sees one. A note is
  capped at `PostService.MaxContentLength` (5000 chars, 400; the composer implies none) on both routes; words on a card at 2000.
  Ids in routes and logs must match `FeedText.IsId` (else 404, logged as `(malformed)`); logged reasons go through `FeedText.LogSafe`.
- **Words withdrawal**: `DELETE /api/feed/items/{cardId}/words` clears the signed author's OWN `SHARED` words (`text` null,
  `state` = `WORDS_WITHDRAWN`; the row stays; `FeedActivityText.Of` returns null for it); 404 when they have none.
- **Moderation is a state, not `retractedAt`.** `POST /api/admin/feed/cards/{id}/retract {reason}` (same two admin policies as
  the backfill) decides from `FeedModeration.IsModerated`: when the card is not currently moderated it ALWAYS writes a new
  `Moderated` activity (reason in `text`) strictly later than the latest `ModerationLifted` (`max(now, lastLifted + 1 ms)`)
  and ensures `retractedAt` is set; when already moderated it is a no-op. The activity's `state` is `SET_RETRACTED` when
  that retraction is what set `retractedAt`. `POST .../unretract {reason}` writes `ModerationLifted` strictly later than the
  last `Moderated`; for a person-written NOTE (which no projector restores) it also clears `retractedAt`, but only when the
  last `Moderated` carries `SET_RETRACTED` (a note retracted for another reason stays retracted). A projector card stays
  retracted until the projector re-checks its object. Both actions run under the card's lock (`feed-card:{id}`) and then the
  subject's lock, in one transaction, so retract/lift/retract in quick succession ends retracted. The service reads time
  from `TimeProvider`, truncated to the millisecond the database keeps. While moderated, a re-publish is 422, and a
  retracted note reads as missing to its author, so editing cannot restore it.
- **One system-card predicate**: `FeedProjectionRules.IsProjectorCard` / `IsProjectorWritten` (sourceType set, or a
  subject other than NOTE) is the only definition. `PostService.WrittenByAPerson` is its negation, and `UpdateAsync` (so
  pin, content and visibility changes) and `DeleteAsync` refuse any row it matches; "my posts" and field-note streams list
  only the rest. An object card's audience therefore changes only through `FeedPublishService`, and only by narrowing.
- **No public card under a private project**: one rule, the projector's `FeedProjectionRules.Scoped`. Every resolver computes
  the parent project's publication and a PUBLIC audience becomes PROJECT_MEMBERS until it is published (OPPORTUNITY and
  EVENT pass it to the projector's own `Enter`/`Retain` through `ProjectPublished`; TASK, PROPOSAL and PRODUCT apply
  `Scoped` directly). A new card is created team-only; a stored public card is narrowed on the next publish; the read gate
  (`OnAVisibleProject`) hides it from strangers either way. The earlier 422 for these cases is gone: same audience as the projector.
- `PostService.UserAuthorablePostTypes` no longer lists PROPOSAL or SHOP_ITEM (object kinds now); stored rows of those
  types read as before.

### Who may publish what

Seen = the object's own page rule; may share = plan assumption 7 (creator/owner or member of its project or guild).
Order of answers: 404, then 403, then 422 (no card possible), then 429.

| kind        | seen when (404 otherwise)                                                                                                                                                                                                                                                                     | may share (403 otherwise)                                                       | card possible when (422 otherwise)                                                        | audience                      |
| ----------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------- | ----------------------------- |
| PROJECT     | not DRAFT, or creator/member (`ProjectQueryFilters.VisibleTo`, ProjectServices.cs:106)                                                                                                                                                                                                        | creator or member (`IsProjectMemberAsync`, HierarchyAuthorizationService.cs:69) | `publishedAt` set (`Enter`, FeedProjectionRules.cs:219)                                   | PUBLIC                        |
| TASK        | its project is visible (TasksController.cs:271)                                                                                                                                                                                                                                               | member of its project                                                           | always                                                                                    | PUBLIC (team until published) |
| OPPORTUNITY | `VisibleOpportunities` (OpportunityServices.cs:131): visible project and (not DRAFT, or poster, or project team)                                                                                                                                                                              | poster, or member of its project, or owner/member of its guild                  | new: OPEN; kept: not DRAFT (`Enter` :284, `Retain` :358)                                  | PUBLIC                        |
| EVENT       | project visible AND (organizer, or the event's own audience: PUBLIC and not DRAFT; PROJECT_MEMBERS needs project membership; GUILD_MEMBERS guild membership; INVITE_ONLY organizer only). EventServices.cs:41 has no viewer rule; the audience is `EventAudience`, FeedProjectionRules.cs:456 | organizer, or member of its project or guild                                    | SCHEDULED/LIVE with an audience (`Enter` :309); kept: not DRAFT/CANCELLED (`Retain` :359) | the event's own               |
| GUILD       | everyone (GuildsController.cs:52 has no gate)                                                                                                                                                                                                                                                 | owner or member                                                                 | always                                                                                    | PUBLIC                        |
| PROPOSAL    | `VisibleProposals` (GovernanceServices.cs:271): visible project and (not DRAFT, or creator, or project manager)                                                                                                                                                                               | creator or member of its project                                                | not DRAFT, not CANCELLED                                                                  | PUBLIC                        |
| PRODUCT     | its project is visible; an inactive product only to its owner and the team. **No rule exists today** (ProductsController.cs:19 and routers/product.ts are ungated), so this is the stricter fail-closed choice                                                                                | owner or member of its project                                                  | `isActive`                                                                                | PUBLIC                        |
| MEMBER      | yourself only (anyone else: 403)                                                                                                                                                                                                                                                              | yourself                                                                        | the projector's `IsEligibleMember`: verified email and a name                             | PUBLIC (see below)            |
| NOTE        | n/a                                                                                                                                                                                                                                                                                           | with `projectId`/`guildId`: member only (PostsController.cs:184)                | non-empty content                                                                         | the request, or PUBLIC        |

Audience derivation per kind: PROJECT, OPPORTUNITY, EVENT, GUILD from the projector's `Enter`/`Retain`; TASK, PROPOSAL,
PRODUCT from their own rule here (PUBLIC while the project is published); MEMBER from `FeedProjectionRules.Evaluate`; and
for every kind that hangs off a project, PUBLIC is withdrawn while that project is not published. Guild-scoped objects have
no extra rule: a guild has no privacy setting (GuildsController.cs:52).

Introduction: the second call edits the one `INTRODUCED` activity (`sourceKey introduced:{userId}`) on the projector's
MEMBER card (built with `FeedProjectionRules.ToPost` when the projector has not drawn it yet). The card is `PUBLIC`; the
read gate hides MEMBER cards from anonymous viewers (`PostVisibilityPolicy`).

**Intro prompt** (`FeedIntroService`, `GET /api/feed/intro` returns `{ show }`, `POST /api/feed/intro/dismiss` returns `{ show: false }`): `show` is true only when `User.introDismissedAt` is null AND the member has no row matching `FeedPostOrigin.WrittenByAPerson` (the negated system-card predicate, so a shared object card or projected "joined" card does not count) AND no `INTRODUCED` activity. Dismissal stamps `introDismissedAt` once; a second call changes nothing. Writing a note or an introduction turns it off with no dismissal.

**For the read side (never serve):** `MODERATED` and `MODERATION_LIFTED` activity rows, their `text` (the moderator's reason)
and the moderator's `actorId` must never appear in `activity.latest` or any other response; `SHARED` rows whose `state` is
`WORDS_WITHDRAWN` have no words to show.

## S4: activity-aware ranking, paging and the read contract (unified feed)

Everything here is read-side. A row the projector has not touched (NULL `lastActivityAt`, `subjectKind`, `activityState`,
`snapshot`, no `FeedActivity`) behaves exactly as before: time is `COALESCE(lastActivityAt, createdAt)`, subject is NOTE
(`subject: {kind: "NOTE", id: <post id>}`), no state, empty activity, priority `normal`.

**Ranking.** `score = max(Q,1) x decay x affinity x novelty x stateBoost`. Decay is measured from
`FeedCandidate.EffectiveAt` (`LastActivityAt ?? CreatedAt`). `stateBoost = 1 + Feed:StateBoostPerTransition x
min(transitions, Feed:StateBoostCap)` where transitions are significant `FeedActivity` rows with `occurredAt` in
`(asOf - Feed:StateBoostWindow, asOf]` (`IFeedReadStore.ReadTransitionCountsAsync`, one grouped read per window read). Defaults
0.25 / 7 days / 3; an invalid or out-of-range value falls back to its default (`FeedRankingOptions.FromConfiguration`, never
throws). Ties: score, then effective time, then `id DESC`. The 6 h bump cooldown is the projector's (it decides when
`lastActivityAt` moves), not the ranker's.

**Significant transition** = a `FeedActivity` row with a non-empty `state` whose `kind` is not SHARED / COMMENT / REPLY / NOTE
(`FeedActivityRules.IsTransition`, one expression used in SQL). Contract for the projector lane: write `state` only for real
state transitions; write plain activity (a share, a member joining that is not "first member") with `state` NULL.

**Keyset.** Every order and range is `(COALESCE(lastActivityAt, createdAt) DESC, id DESC)` (`Newest`, `Below`, `AtOrAbove`); the
read gate and the `<= asOf` bound use the same expression. `FeedKey.CreatedAt` carries that effective time (wire format
unchanged). The plain partial index `(lastActivityAt DESC, id DESC)` cannot serve a COALESCE order; once the backfill makes
`lastActivityAt` NOT NULL, drop the COALESCE (or index the expression). Trigger: the home read shows in the slow-query log.

`FeedSql.EffectiveAt` is that COALESCE as an EF built-in function (registered in `ArdaNovaDbContext`): a plain `??` throws "cannot apply binary operation on timestamp with time zone and timestamp without time zone" whenever Npgsql legacy timestamp behaviour is off (the test host), because `lastActivityAt` is mapped `timestamp(3)` and `createdAt` is not. Production has both columns as `timestamp`, so SQL sees one type there. `FeedReadFlowTests` sets `Timezone=UTC` on its connection so the mixed-type COALESCE of the EnsureCreated schema is exact on a server in another zone.

**Why a bump never repeats a card.** The cursor pins `asOf`, and the candidate query is `effective <= asOf`:

1. _Served, then bumped_: its effective time jumps above `asOf`, so no later page of this scroll reads it again. Never twice.
2. _Not yet served, then bumped_: it also jumps above `asOf`, so this scroll never reaches it. **Third accepted skip** (beside the
   two under §Paging): a visible card skipped for the rest of one scroll. A fresh scroll shows it first, and
   `GET /api/feed/new-since` counts it so the client can offer "N updated" (refetch from the top). Proofs:
   `ABumpedCard_AlreadyServed_...`, `ABumpedCard_NotYetServed_...`.

**new-since** (`FeedService.CountNewSinceAsync`, `GET /api/feed/new-since?asOf=&scope=&view=&kinds=`): the same gate, scope, view
and kinds as the page, counting `asOf < effective <= now` among cards a page would serve, at most 99 (`{count, capped}`; it reads
the newest 100 rows, never the table).
Rate limit: the global per-actor limiter that covers `GET /api/feed`. Own bumps are counted (the client refetches anyway).

**Views and kinds** (`ApplyFilter`, composed after the gate so they only narrow). `needs-you`: raised cards (a transition in the
boost window) on projects/guilds the viewer created, owns or belongs to, opportunities/events they own, or tasks assigned to
them, plus cards of their assigned tasks that are not COMPLETED. `following`: project/guild follow or membership, the subject being
a followed project/guild, or a followed author. `mine`: authored by the viewer, on a project/guild/opportunity/event they own,
their MEMBER card, or their assigned tasks. Personal views for a signed-out reader are an empty page, never the public feed.
`kinds`: a NULL `subjectKind` counts as NOTE; unknown names are ignored and a list naming every kind filters nothing. The cursor
binds `scope|view;kinds` (`FeedFilter.Key`), so changing view or kinds with an old cursor is a 400, like changing scope. The
viewer's objects come from `IFeedReadStore.ObjectsOf` as deferred subqueries on the same context, so they run inside the page SQL,
unbounded by the viewer's history.

**Card read contract.** `subject`, `state`, `activity` (count + newest 3), `priority`, reason `StateChanged` (about = state code,
text "Now in review"); additive, so old clients ignore them. Rules, all fail-closed:

- `state` / `activity` / `priority: raised` / the `StateChanged` reason are emitted only when the viewer may read the OBJECT:
  the card passed the gate and, for a PROJECT or TASK subject, the object's project passes `ProjectQueryFilters.VisibleTo`
  (an unresolvable task fails closed). Otherwise `state` is null, `activity` is `{count: 0, latest: []}`, priority `normal`.
  `ReadableObjectsAsync`; proof `StateAndActivity_NameAnActorOnlyToSomeoneWhoMaySeeThem_...`.
- An actor's name is included only when the actor's profile is visible to the viewer. No profile-visibility setting exists, so the
  one rule (`ActorNameFor`) is "signed-in members see members; signed-out sees no actor names". Change it there when the setting lands.
- `state.changedAt` / `actorName` come from the newest significant transition whose state equals `activityState`, else
  `lastActivityAt ?? createdAt` and no actor. `activity.latest[].text` is always null for now (`FeedActivity` has no text column).
- **Snapshot rule: hydration is fail-closed with no exception.** If an envelope's source cannot be re-read (unreadable kind,
  read error, missing row) its card is skipped for that request, snapshot or not. `Post.snapshot` is never a substitute for the
  re-read, and no read path serves a card from it. It may only supply presentation fields of a card whose source WAS re-read and
  passed the visibility checks in this request (nothing uses it that way yet). Proofs: `ACardWhoseSourceCannotBeRead_...`
  (unreadable source with a snapshot; object went private after the snapshot), `ACardWhoseSourceIsGone_...`.

**Activity never moves what a viewer cannot be served.** (1) A PROJECT or TASK card is a candidate only while its object's
project passes the project page rule for that viewer (`OnAReadableSubject`, in the shared query, so rank, keyset position and
new-since all start from the same set); a bump on an object that just went private moves nothing, before the projector
retracts the card (`AnObjectThatGoesPrivateAfterAStateChange_...`). (2) new-since reads the newest 100 candidates and counts
only those that pass the serving checks (`ServableAsync`: source re-read, audience and targets unchanged, then
`ReadableObjectsAsync`), so it may under-count but never counts a card a page would drop. (3) Ranking is per card
(`score` has no cross-card term), so a card hydration drops cannot change the order of the others; it only costs a refill round
and is fingerprinted as served, as before. (4) "A cursor can only skip, never reveal" still holds under the new keyset: the
cursor carries only keys and fingerprints of rows the viewer's own gate returned, every page re-applies the gate, and a forged
key just selects a range of what the viewer may already read; the bumped-card skips are the third accepted skip above.

**After the projector's subject folding (S2).**

- **Task cards.** A task has one card from creation and keeps `PostType.TASK_COMPLETED`, so nothing on the read side infers
  "completed" from the post type: it reads `subjectKind` and `activityState` (the client's `lib/feed/registry.ts` still maps by
  post type and belongs to the card lane to move onto `subject`/`state`).
- **Help requests.** A TASK card with a `HELP_REQUESTED` activity is asking for help: `AskedTasksAsync` reads the task
  (`IFeedReadStore.ReadHelpTasksAsync`), requires it on the card's own project and the object readable, and fills `task` and
  `viewer.canClaim` (the same `TaskClaimRule`; the asker is the activity's actor, never offered their own ask). A legacy
  HELP_WANTED post still renders through its own `taskId` until the backfill retracts it. `HELP_REQUESTED` and `UPDATED` carry
  no state transition (`FeedActivityRules`), so they never raise a card.
- **MEMBER / PROPOSAL / PRODUCT** cards have no `sourceType`: `ServableAsync` re-reads them with
  `IFeedSourceReader.ReadSubjectsByIdsAsync` and serves only if the subject exists, `Retain(subject)` equals the stored audience
  and `TargetsOf(subject)` equals the stored targets; an unreadable kind or missing subject drops the card. A MEMBER card is drawn
  from the re-read account: display name, avatar (the author) and headline (first line of the bio), never the email or other
  profile fields. The anonymous exclusion of MEMBER lives in `PostVisibilityPolicy`, so every read, new-since, view and hydration
  inherits it. Proof: `AMemberCard_...`, `AProposalOrProductCard_...` (a draft project's cards never reach a stranger).

**Review round (new-since, counts, names).**

- **One names rule** (`NameVisibleTo`). A signed-out reader gets the card's `author.name` only (the person who wrote or owns the
  card) and no other person's name: `state.actorName`, `activity.latest[*].actorName`, `task.askedBy` and `task.assigneeName` are
  null or omitted. A signed-in reader gets those names where the person's profile is visible to them (today: any signed-in member).
  One function decides all four; it is the single place to change when a profile-visibility setting exists. The public project and
  task pages have their own reads and are unaffected. MEMBER cards (hidden from the signed-out) show only name, avatar, headline.
  Proof: `EveryNameOnACard_ButItsAuthors_FollowsOneRule_...`.
- **new-since is a signed-in feature.** A signed-out call answers `{count: 0, capped: false}` without a query. Signed-in calls sit
  under the global per-actor limiter (the same one as `GET /api/feed`) and a 12 s per-viewer cache keyed by viewer, scope,
  view/kinds and a 10 s `asOf` bucket (`IMemoryCache`, optional on the constructor), so polling cannot multiply the gated read.
  `capped` is `servable >= 99`, the count of cards a page would serve, not the size of the candidate head.
- **Activity count = visible rows.** `activity.count` is counted in the same read as `latest`, excluding MODERATED,
  MODERATION_LIFTED and HELP_WITHDRAWN (`FeedActivityRules.Hidden`); the stored `activityCount` is never served, so it cannot
  reveal moderation.
- **Object check for every project-bound kind.** `state`, `activity`, `detail` and the state reason need the viewer to open the
  object's project for PROJECT, TASK, OPPORTUNITY, EVENT, PROPOSAL and PRODUCT cards (`ReadSubjectProjectsAsync`; "" = no project,
  e.g. a guild event; a missing object fails closed).
- **`asOf` on the page.** `FeedPageDto.AsOf` is the instant the scroll is pinned to (the cursor's, else now); the client passes it to
  new-since.
- **Guild activity follows the draft rule.** `PROJECT_ADDED` on a guild card is written only while the project is not a DRAFT (a
  cancelled project can go back to DRAFT with `publishedAt` still set).
- **Activity words** (`ActivityItemOf`). `activity.latest[*].text` is `FeedActivityText.Of(kind, text, state)` for SHARED and INTRODUCED
  rows only (the `state` of those kinds may hold older words, so it is never served as `state`); withdrawn words
  (`WORDS_WITHDRAWN`) give null. MODERATED / MODERATION*LIFTED rows, their reason text and their moderator are excluded in the read
  (`FeedActivityRules.Hidden`), and activity is read only for cards the viewer is served and whose object they may open, so words
  never show on a card they are not served. An introduction's words show on the MEMBER card. Proof:
  `SharedWords_ShowForWhoeverIsServedTheCard*...`, `AnIntroductionsWords\_...`.

**Deferred.** (1) The viewer's own bump counts in new-since (cheap fix: exclude cards whose newest `FeedActivity.actorId` is the
viewer, once the projector always writes it). (2) `needs-you` has no per-kind "actionable" table beyond tasks; opportunity
applicants and proposal votes join when S8 lands.

## Cards of deleted objects (2026-12-01)

A card with no source row (`sourceType` null: a published one, `FeedPublishService.NewCard`) about a PROJECT, TASK, OPPORTUNITY,
EVENT or GUILD has nothing the read side re-reads, so a deleted object left its card served (its target FKs only null out).
`FeedService.ServableAsync` now also requires the object to exist (`IFeedReadStore.ReadExistingSubjectsAsync`, one query per
kind); a failed read drops those cards (fail closed). Source-keyed cards were already dropped by the source re-read, and MEMBER,
PROPOSAL and PRODUCT cards by the subject re-read. Test: `FeedReadFlowTests.DeletedObjects`.

## Note images

A NOTE publish may carry up to `FeedPostMedia.MaxItems` images (`FeedPublishRequest.Media`). Each key must be the author's
own upload under `posts/` (`FeedPostMedia.IsAllowedKey`: well formed, public folder, owner segment); anything else is a 400.
They are stored in `Post.metadata` as `{"media":[{"bucketPath","alt"}]}` and read back into `FeedCardDto.Media` for a person's
own post only, re-checked on read. Clients render them through `/api/media/<key>`.


## List rows (feed post per listed object)

A list page (Governance, Guilds, Events, Opportunities, Projects) shows the same card as the stream, so it needs each object's feed post:
`IFeedService.GetSocialAsync` (`FeedService.Social.cs`), `GET /api/feed/social?kind=&ids=` (comma-separated, at most 50: the largest page a list page asks for in one chunk; ids are `[A-Za-z0-9_-]{1,100}`, kinds are exact names, so `4` is refused), tRPC `feed.social`,
client hook `useListSocial`. A list DTO carries no post id, and five services own five DTOs, so the join lives here once instead of in each.

- **One gate, shared.** `FeedService.ReadableCards(viewerId)` is THE read gate (`ReadableBy`, `OnAReadableSubject`, the hidden-account rule); page candidates, `HydrateAsync`,
  `CountNewSinceAsync` and `GetSocialAsync` all compose it, so a gate change cannot miss one. `GetSocialAsync` then runs the stream's "still servable" re-check
  (`ServableAsync`) and builds everything from the live set.
- **Found by subject.** `Post.subjectKind = kind AND subjectId IN ids`, through that gate. More than one card for an object reads as the oldest (the publish lane's lookup order). An object with no readable
  card is simply absent from the answer; the client shows no social controls for it.
- **Same facts as the stream card.** `FeedSocialDto`: `PostId`, `Counters` (likes, `commentsCount`), `Viewer` (`RelationOf`, so `IsFollowing` is the
  card's project or guild follow), `Activity` (`ActivityOf`, only when `ReadableObjectsAsync` passes), and the post's project or guild so Follow has a subject
  where the list row names none (an event, an opportunity). There is no per-viewer "liked" fact on the stream card either; the toggle starts unpressed.
- **Query count is independent of the page size.** One posts query, then one batch each: viewer follows (signed in only), subject projects and visible projects
  (project-hanging kinds only), activity, names. `AListPage_IssuesTheSameNumberOfQueries_ForOneObjectOrTwelve` pins it. Revisit trigger: a list page over 50 rows in one chunk.
- **Indistinguishable.** A hidden, private, moderated, retracted or vanished object answers exactly like one that never existed (empty `Items`), and there is no early return when nothing is
  readable, so the same reads run. Residual: the store skips its own empty-input queries (activity, names), a sub-millisecond difference.
- **Index and rate limit.** Plain `Post(subjectKind, subjectId)` index (migration `20261208000000_post_subject_index`; the partial unique one is still owed). Policy
  `feed-social-read`: per actor, else per `X-Forwarded-Client-Ip` (which the BFF sets from the trusted `x-real-ip`), else one tight shared bucket.
- **Acting on a post id.** Like, reply, share and bookmark resolve the post through `PostService.LoadVisibleAsync`: `ReadableBy`, plus (for everyone but the author) the moderation hold and
  the hidden-account rule, so a post id from a list row lets nobody act on a post they cannot read.
