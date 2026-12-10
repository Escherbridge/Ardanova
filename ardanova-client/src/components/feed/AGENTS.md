---
type: reference
---

# components/feed — the polymorphic feed kit (SR-03 Phase 3, Lane F)

Plan: `conductor/tracks/mvp-readiness-loop_20261026/SR-03-PHASE3-PLAN.md` §1-§5. Server side:
`ArdaNova.Application/Feed/AGENTS.md`. The composer (`field-note-composer.tsx`, parts in `composer/`, see
`composer/AGENTS.md`) and its audience wording (`field-note-audience.ts`) were rebuilt in Phase 3 (Lane C and the
final join); the old project field-notes list and card were deleted at the final join.

## Component map

| Export                                      | File                                        | Role                                                                                                                                                            |
| ------------------------------------------- | ------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `FeedStream`                                | `feed-stream.tsx`                           | `feed.getPage` infinite query for one `scope`, sentinel + "Load more", end row, optimistic Follow                                                               |
| `FeedCard`                                  | `feed-card.tsx`                             | One card for every object: resolves the registry spec, the one action, the reason, and hands them to the frame                                                  |
| `useListSocial`                             | `lib/feed/use-list-social.ts`               | A list page's social layer: one `feed.social` read per page, `cardProps(row)` gives a row the stream card's like, reply, activity and Follow (section One card) |
| `FeedCardFrame`, `FeedCardMeta`             | `feed-card-frame.tsx`, `feed-card-meta.tsx` | The one frame: fixed meta row, reason line, body slot, tags, footer, reply slot (§Unified card)                                                                 |
| `FeedStateBadge`                            | `feed-state-badge.tsx`                      | The card's one state badge (wraps `ui/state-badge`; tone from `lib/feed/state-tones.ts`)                                                                        |
| bodies                                      | `bodies/*`                                  | `NoteBody`, `TaskBody`, `ProjectBody`, `OpportunityBody`, `EventBody`, `GuildBody`, `ProposalBody`, `ProductBody`, `MemberBody`, `ActivityStrip`, legacy bodies |
| `WithdrawWordsButton`                       | `withdraw-words-button.tsx`                 | "Remove my note" on a card carrying the reader's own shared words (`feed.withdrawWords`)                                                                        |
| `FeedViews`, `useFeedFilters`               | `feed-views.tsx`                            | View tabs (`?view=`) and kind filter (`?kinds=`, in the shared `FeedFilterToolbar` panel) in the URL; see `app/dashboard/AGENTS.md`                             |
| `UpdatedPill`                               | `updated-pill.tsx`                          | "N updated" / "99+ updated" button in a zero-height live region                                                                                                 |
| `IntroduceYourself`                         | `introduce-yourself.tsx`                    | One quiet card above the stream while `feed.intro` says `show`                                                                                                  |
| `PostToFeedControls`, `ShareToFeedButton`   | `post-to-feed.tsx`                          | "Post to the feed" checkbox on create forms (and a proposal's Publish); "Share to feed" on object pages (`usePostToFeed`)                                       |
| `InlineReply`                               | `inline-reply.tsx`                          | Mounted only while open: newest reply (at most one) + composer. Closed cards make no reply reads                                                                |
| `LikeToggle`, `LikeCount`                   | `like-toggle.tsx`                           | The quiet approval toggle beside the counters (§Like toggle); the bare count where there is no toggle                                                           |
| `SubjectChip`                               | `subject-chip.tsx`                          | Project/guild link + Follow toggle (handler supplied by the mounting lane)                                                                                      |
| `ColdStartRow`                              | `cold-start-row.tsx`                        | Where `nextCursor` is null: sector chips passed in + "Start a project"; empty platform = one line + same action                                                 |
| `HashtagText`, `HashtagChip`, `HashtagList` | `../hashtags/`                              | `#tag` → `/tag/[tag]` links; see §Hashtags                                                                                                                      |

Pure logic lives in `src/lib/feed/` (`primaryActionFor`, `FEED_CARD_REGISTRY`, `reasonFragment`, `feedRoutes`,
`mergeFeedPages`, `sectorsSeen`, `feedSubjectKey`) so pages can reuse it without React. The one hook there,
`use-subject-follow.ts` (the shared Follow dispatch), is imported by path and kept out of the React-free index.

## One action

Every card renders exactly one primary action (`data-primary-action`; the render test proves the count and that
the accessible name contains the visible label, WCAG 2.5.3). `primaryActionFor` reads only server-computed facts:
`postType`, `viewer.{isMember,isFollowing,canClaim}`, `task`, and the card's links. It never reads reason text.
A help ask may add one secondary "Message" (a draft DM; never on your own or a finished ask). A legacy HELP_WANTED row
messages its author; a TASK card that folded the ask messages `task.askedBy` (sent only when that person's profile is
visible to the reader, so there is no Message without it).

| Card                                                                                          | Action                                                                                                                                                                                                                       |
| --------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| POST, PROJECT*UPDATE, GUILD*\*, MEMBER_JOINED, PROPOSAL, SHOP_ITEM, PROJECT_LAUNCHED, unknown | Reply (inline)                                                                                                                                                                                                               |
| TASK_COMPLETED, MILESTONE                                                                     | Open board → `/projects/{slug}/board`                                                                                                                                                                                        |
| FUNDING_PROGRESS                                                                              | Back this → `/projects/{slug}/invest`                                                                                                                                                                                        |
| OPPORTUNITY_OPENED / \_UPDATE                                                                 | Apply → `/opportunities/{slug ?? id}`                                                                                                                                                                                        |
| EVENT_SCHEDULED                                                                               | See events → `/events`                                                                                                                                                                                                       |
| DISCUSSION                                                                                    | Reply → native thread (`?tab=comments`, or the opportunity); the API refuses replies on the card                                                                                                                             |
| HELP_WANTED, first row wins                                                                   | no task facts → Reply · DONE → Open board · PICKED_UP → Reply · `canClaim` → **Pick up task** → `/tasks/{id}` (paid or not: the task page makes the one readiness read) · otherwise → Reply. No Apply row (plan Revision 2). |

A missing fact (no project, no opportunity) falls back to the inline Reply rather than a broken link.

**Object cards (a `subject` other than NOTE) are routed by `subject.kind` and `state.code`, never by `postType`.**
`primaryActionFor(card, viewerId?)` checks the subject first; a NOTE falls through to the table above. Every href comes
from `feedRoutes` (`lib/feed/routes.ts`).

| Subject     | Action                                                                                                     |
| ----------- | ---------------------------------------------------------------------------------------------------------- |
| NOTE        | Reply (legacy PostType rows keep the table above)                                                          |
| TASK        | `viewer.canClaim` -> **Pick up task**, else Open task -> `/tasks/{id}`                                     |
| PROJECT     | Open project -> `/projects/{slug}`                                                                         |
| OPPORTUNITY | Apply, or View role once `FILLED`/`CLOSED` -> `/opportunities/{slug ?? id}`                                |
| EVENT       | RSVP, or View event once `ENDED` -> `/events/{id}` (its own page: `app/events/[id]`)                       |
| GUILD       | Open guild -> `/guilds/{slug}`                                                                             |
| PROPOSAL    | Vote while `OPENED`, else Open -> `/governance/{id}` (`feedRoutes.proposal`)                               |
| PRODUCT     | View item -> `/projects/{slug}/shop/{id}` (`feedRoutes.product`)                                           |
| MEMBER      | Say hello (inline reply) when they wrote an introduction and the viewer is someone else, else View profile |

The label stays "Pick up task" (the task page's own button and the legacy row use it), not the shorter "Pick up".

## Unified card

One frame, many bodies. `FeedCard` -> `feedObjectOf(card)` (`lib/feed/registry.ts`) -> `FeedCardFrame`.

- **Meta row, fixed order** (each slot has `data-meta`, so the order is testable): avatar, author, KIND LABEL + icon,
  time, subject chip, then at most one state badge pushed right. Text never below 12px.
- **Registry.** `FEED_OBJECTS` is keyed by `subject.kind` (`satisfies Record<FeedSubjectKind, ...>`): label, icon, `Body`,
  `stateOf`, `priorityOf`. `LEGACY_FEED_OBJECTS` keeps the old PostType kinds for NOTE-subject rows (HELP_WANTED,
  FUNDING_PROGRESS, ...). An unknown subject kind is NOTE after the contract parse and again in `subjectKindOf`; an
  unknown PostType is a note.
- **Task cards keep `postType: "TASK_COMPLETED"` whatever their state.** Nothing reads "completed" from the type: a task's
  words come from `state`. A task asking for help is a TASK card with a `HELP_REQUESTED` activity entry or `task` facts; its
  badge reads "Help requested" (signal) while it is still OPEN/REOPENED.
- **Priority.** `priority === "raised"` sets `data-priority="raised"`, the red left rule and a visually hidden "Updated" in the
  article's accessible name. No other colour or badge. A legacy help ask keeps the rule it always had.
- **Reason line** sits under the meta row. `StateChanged` is a contract reason kind: on a card with a `state` it renders
  "Moved to {state.label} / {age}"; without `state` the server's text is the fallback (`reason.ts`).
- **State tones** live in one table, `lib/feed/state-tones.ts` (`stateToneOf`); an unknown code is neutral, never an alarm.
- **Bodies read `card.detail`** (per kind, public facts only): product price label and category; proposal close time
  ("Closes"/"Closed") and, once decided, the outcome; job post role and key requirement (its status only when the frame
  has no state badge for it, so the same word is never said twice); event start, end and place; member headline;
  project problem (else the link's summary) and stage. No detail, or an older API, draws the title alone. Never a vote
  tally, a per-member amount or a private field.
- **Activity strip** (`lib/feed/card-facts.ts`): the latest 1-3 entries as sentences, omitting the actor when the contract does
  ("Completed / 2h", never "undefined completed"). An entry with words (a member's shared words or introduction) reads
  "Name: words", clamped to two lines; with no name, the words alone. Entries with no sentence and no text are dropped
  rather than shown as codes. Members joining inside a week collapse to "N members joined this week". A body that shows
  an entry itself (the help ask, a member's introduction) tells the strip to omit it.
- **Tags** show the Tag table's label from `card.tags` (no extra request); a hashtag with no label shows as "#tag".
- **Remove my note.** The contract names an activity's actor but carries no id, so `hasOwnSharedWords` only decides
  whether to OFFER the button (a `SHARED` entry with words whose actor name equals the reader's name, passed as
  `viewerName`). The server removes only the signed author's own words and answers 404 when there are none, so a
  namesake sees a refusal, never someone else's words removed.

## Tolerant reader

The API ships new PostTypes and reason kinds before this client knows them (`src/lib/AGENTS.md` §Tolerant enum
reads). `FEED_CARD_REGISTRY` is a `satisfies Record<KnownFeedPostType, FeedCardKind>`, so a type added to the
contract is a compile error until it is mapped; at runtime an unmapped type renders as a plain POST. Unknown reason
kinds are the only place the server's `text` is shown.

## Reasons

One fragment per card, rendered from `kind` + `aboutId` with names taken from the card itself ("Following Barn
raising", "You're on P", "New in Construction", "#carpentry"). "Your activity" renders nothing: the name on the card
already says it. On a project/guild/tag stream a reason naming that same subject is dropped; a sector match on a
tag page stays, because it explains why an untagged card is there. Novelty (`NewInSector`, `NewProject`) is dropped
on project and guild pages (walkthrough W-L2, plan §5 "a reason must add information"): the server emits it in every
scope, so on a project's own page it read "New in Construction" on every card, a member's own post included. It stays
on Home and tag pages, where it is news.

## Hashtags

`hashtag-tokens.ts` mirrors `Hashtags.cs`: same look-behind (no mid-word, `/#anchor`, `&#39;`, `##x`), same 2-40
class with `\p{M}`, same ends-trim and lowercase, same 10-per-post cap. It matches the raw copy (the server NFKCs
first), so the writer's characters render exactly as typed. A card shows tag chips only for tags its visible copy
does not already link inline. A chip shows the Tag table's label when the card's `tags` has one (`HashtagList labels`),
else "#tag".

## FeedStream

- **Paging contract (Feed/AGENTS.md §Ranking, MED-C):** keep fetching while `nextCursor` is non-null, even after a
  short or empty page; only `null` ends it. The sentinel never unmounts, so a short page leaves it in view and the
  effect fires again when the page lands.
- **Two guards, each pinned by a test that goes red without it:** the effect depends on `pagesLoaded`, because a
  fast answer can land before any render commits `isFetching: true`, so `shouldLoadMore` never changes and the
  scroll would stall (zero-latency edge). `!isFetchNextPageError` stops a failed page from re-requesting itself
  while the sentinel stays in view (5 ms edge, so the in-flight render commits). `!isFetching` also keeps
  auto-paging from cancelling a background refetch, which `fetchNextPage` does by default.
- **Views, kinds, restart:** `view` and `kinds` are part of the query input (`feedInputFor`; `all` and no kinds are
  left out), so changing either is a new query with no cursor. `restartAndReveal` (imperative handle) trims to the first
  page and refetches; `showUpdates` adds the "N updated" pill, counted from the first page's own `asOf` (the instant the
  server pinned the scroll to; a UTC time that arrives without its "Z" gets one). An older API that sends no `asOf` gets
  no pill. The stream does not refetch on window focus.
- **Dedupe:** `mergeFeedPages` shows each id once. There is one card source: the server. A just-published post reaches
  the stream because the composer invalidates `feed.getPage` (and `feed.newSince`); nothing builds a card client-side.
  An ask edit patches every cached copy (`withCardPatched`, from the composer's `post.update` success).
- **Follow:** optimistic per subject key, so every card of one project flips together; a rejected handler reverts
  and toasts `describeMutationError`. Team members never see the toggle. A page that owns a subject's follow state
  elsewhere (the project page's header button) passes it as `following` (by `feedSubjectKey`), which wins over the
  stream's own override for that key. `onToggleFollow` is `lib/feed/use-subject-follow.ts` on every mounting page.
- **ARIA feed pattern:** `role="feed"`, `aria-busy`, articles with `aria-posinset`/`aria-setsize` (-1 while more
  may load), Page Down / Page Up between articles. "Load more" stays visible as the non-observer fallback.

## Counters

Raw likes and replies, small, mono, only when non-zero. Ranking ignores the raw numbers (distinct people only), so
they are never styled or ordered as a quality signal. Share counts are not shown: they are inflatable by one account
(Feed/AGENTS.md §Deferred) and showing them is that note's trigger.

## Like toggle

Owner default SR-03-D3 (DECISIONS-LEDGER): distinct non-author likes are the ranker's main quality signal, so
removing likes from the main surface would starve ranking. The one-action rule governs the primary CTA, not a passive
approval, so a card carries a quiet "Like" toggle beside its counters and never a `data-primary-action`.

- **Who sees it:** a signed-in reader on someone else's card. The author (whose like the ranker ignores) and a
  signed-out reader (the procedure is protected) see only the count.
- **State:** `aria-pressed`; the label stays "Like" so the accessible name keeps its visible label (WCAG 2.5.3).
- **Optimistic, then the server wins:** the tap flips state and count at once; success replaces the count with the
  API's `likesCount` (others' likes included); failure restores both and toasts `describeMutationError`. One request
  at a time, because a like and an unlike in flight together could land in either order. The API's like/unlike are
  idempotent, so a replayed tap never double-counts.
- **Proof:** `like-toggle.test.tsx` drives a real tRPC client through the real `postRouter` and API client in-process;
  only the .NET HTTP edge is faked.

## Inputs (what mounting lanes pass) and asks

- **G (Home), H (project page):** `<FeedStream scope viewerId viewerName onToggleFollow following? renderEnd? />`.
  `onToggleFollow(subject, follow)` returns a promise; reject to revert. A scoped stream ends silently unless
  `renderEnd` is given. `viewerName` only enables "Remove my note".
- **Contract (joined at wave 1):** `FeedKitCard` is exactly the contract's `FeedCard`, and `KnownFeedPostType` is
  exactly `FeedPostType` (HELP_WANTED is in `FEED_POST_TYPES`). HELP_WANTED cards carry
  `task: {id, state: "OPEN"|"PICKED_UP"|"DONE", assigneeName, paid}`; the opportunity link carries `slug` (the page
  resolves by slug; an id-only Apply is the older-API fallback). `feedCardSchema` is a plain `z.object`, which strips
  unknown keys: a new card field goes in the contract, not just the DTO.
- **Router name:** the live procedure is `feed.getPage`.

## Deferred

- The card has no "you liked this" fact (`FeedViewerRelationDto` carries none), so the like toggle starts unpressed;
  a reader who liked earlier sees it unpressed until a tap reconciles (the API's like is idempotent, so no double
  count). Revisit by adding `viewer.liked` to the feed read (one `PostLike` lookup per page) when readers report it.
- Reply authors other than you and the asker show no name: `PostComment` carries only `authorId`. Revisit when the
  comment DTO carries a display name.
- No virtualisation; plan §10 trigger: sessions past ~200 cards.

## One card, one toolbar

One object, one card: `FeedCard` is the only card, drawn on the `FeedItemCard` shell (`feed-item-card.tsx`), with the per-kind body in `bodies/*`. `FeedFilterToolbar` + `FeedFilterSelect` (`feed-filter-toolbar.tsx`) are the only filter bar. A list page does not draw its own card: it maps its row with the kind's mapper in `lib/feed/list-cards.ts` (`proposalCard`, `guildCard`, `eventCard`, `opportunityCard`, `projectCard`) and renders `<FeedCard card listing={{ extra, action?, authorHref? }} />`.

| Surface                                                | Card                                            | Filter                                                                                                                     |
| ------------------------------------------------------ | ----------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------- |
| Home (`app/dashboard`)                                 | `FeedStream` -> `FeedCard`                      | `FeedViews`: `FeedKindFilter` (toolbar) + view tabs                                                                        |
| Tag (`app/tag/[tag]`), project Feed tab                | `FeedStream` -> `FeedCard`                      | `FeedKindFilter` (`feed.getPage` takes `kinds` on every scope)                                                             |
| Governance, Guilds, Events, Opportunities, Projects    | `FeedCard` with `listing`                       | `FeedFilterToolbar` (search + Filters + chips)                                                                             |
| People (`app/people`)                                  | `personCard` (MEMBER)                           | `FeedListToolbar`, URL `?q=&show=`, reveal-more paging                                                                     |
| Tasks: `/tasks`, `/dashboard/tasks`, project Tasks tab | `TaskListCard` -> `taskCard` (TASK)             | `FeedListToolbar`, URL (`q item project view`; `tab q status priority type sort view`; `tq tstatus tpriority ttype tview`) |
| Market (`components/market`)                           | `MarketCard` -> `marketCard` (PROJECT, compact) | `FeedListToolbar`, URL `?mq=&mcategory=&mstage=&msort=`, cursor paging                                                     |
| Notes (`app/notes`)                                    | `noteCard` (NOTE)                               | none (a handful of essays)                                                                                                 |
| Home "Your work" rail                                  | the stream card, `density="compact"`, `listing` | none (top three of Needs you)                                                                                              |

`listing` carries what only a list has: `extra` (vote tally, attendance, pay, type, solution), `action` (override; no page uses it now), `authorHref` (`null` for an organizer with no profile), `hideAuthorName` (a guild: the title names it). Tags, skills and specialties are the stream's `HashtagList` links (`tagFieldsOf`). A signed-in reader registers for an upcoming event in place on every surface (`event-register-action.tsx`, the card's one primary action). Titles link to the object's page, the same target as the primary action (`BodyTitleHref`). The stream never shows a vote tally (privacy), so the tally is `extra` on Governance only. A guild row has no founder name (avatar only).

**List rows are posts too (`useListSocial`, `lib/feed/use-list-social.ts`).** A list DTO's id is the object's id, so each page asks `feed.social` once for its ids (server: `Application/Feed/AGENTS.md` section List rows) and `cardProps(mappedRow)` returns the props the stream's card gets: `withSocial` (`lib/feed/list-cards.ts`) swaps in the post's id, counters, activity and the reader's follow (and the post's project where the row names none), `postBacked` turns on like, reply, withdraw and message, and `following`, `followPending` and `onToggleFollow` come from the same `useOptimisticFollow` and `useSubjectFollow` the stream uses (`lib/feed/use-optimistic-follow.ts`). A like, reply or Follow marks `feed.social` and `feed.getPage` stale (`useInvalidateFeedSurfaces`, `refetchType: "none"`: no reshuffle on screen, a fresh read on the next view), so list and stream agree. More than 50 ids are read in chunks. An object with no feed post yet gets none of it: no like, no counts, no Follow. The pages spread `{...social.cardProps(guildCard(row))}` and keep their own `listing`.

### Other lists (people, tasks, market, notes, the Your work rail)

- **Density.** `FeedItemCard` and `FeedCard` take `density="compact"` (a board column, the rail, the market list): same frame and slots, `p-3`, an 8-unit avatar, a smaller title, no body indent. It is a `data-density` attribute plus `group-data-[density=compact]/card:` variants, not a fork. A board or table keeps its layout and renders each item with the card.
- **`listing` additions.** `action` now wins over the derived action (Read note, a PBI Open board, the market funding-tab link). `secondary` is a quiet control beside it (Follow, the task status select), never a second `data-primary-action`. `titleHref` is for a row whose derived action has no link. `hideTime` is for a row with no honest time (a market row with no recorded activity).
- **One task card.** `TaskListCard` (`components/tasks/task-list-card.tsx`) is the only place a task row becomes a card: `/tasks`, `/dashboard/tasks` and the project Tasks tab all render it. State comes from the API status (TODO reads "To do", REVIEW reads "In review"); priority, type and PBI are tag chips; due date, hours, points and units are facts under the body; an unassigned task is owned by its project (the byline links there). Do not set `card.task` on a mapped row: it marks the card a help ask.
- **Filters in the URL.** `useUrlFilters(defaults)` (`use-url-filters.ts`) keeps filter values in `location.search` (push on a change, replace while typing, defaults left out). `FeedListToolbar` (`feed-list-toolbar.tsx`) draws search, the Filters panel, a chip per active field and the one "Clear all". A filtered-empty list says "Nothing matches these filters" and has no button of its own.
- **Paging.** `FeedListFooter` is the stream model (a sentinel near the viewport, "Load more" as the fallback, a silent end). `useRevealMore` pages a list the API returns whole; the market pages by cursor. APIs that cannot page: `user.getAll` pages by number with no search, and `task.getMyTasks` and `task.getAll` (limit 100) return one page, so People and the task lists fetch once and reveal 20 at a time (People still says "Showing the first N of M"). A kanban board shows every card in its column.
- **Not mapped.** Notes has no filter. The project Proposals and Work tabs are outside this pass.
