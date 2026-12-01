---
type: reference
---

# app/dashboard — Home is the feed (SR-03 Phase 3, Lane G)

Plan: `conductor/tracks/mvp-readiness-loop_20261026/SR-03-PHASE3-PLAN.md` §1, §5, Revisions 1-2 (H4).

## page.tsx, top to bottom

Main column (<=40rem): the Feed | Market switch -> in the feed panel: `SetupPrompt` -> `IntroduceYourself` (only when
`feed.intro().show`) -> the composer (`<section id="compose">`) -> `FeedViews` (tabs + kind chips) -> `FeedStream
scope="home"` with the "N updated" pill -> the end row. Rail (lg+, sticky): "Your work" -> the record notes. Below lg
the record notes close the stream (rendered by `renderEnd`) instead of preceding its first card.

## Views, filters and the URL

`?view=` (all | needs-you | following | mine) and `?kinds=` (comma list of subject kinds) are the state
(`useFeedFilters`, History API + `useSyncExternalStore`, the same pattern as `?mode=`); both survive reload and the back
button. Every change is a new `feed.getPage` input, so the infinite query starts at no cursor: a stale cursor against
a new view or kinds is a 400. Changing the view clears the kinds. The Feed | Market `?mode=` is never touched.

Empty copy lives in `FeedEmpty` (page.tsx): All "No posts yet" + "Post an update" (focuses the composer), Needs you
"Nothing needs you", Following, Mine, and a kind filter "No {kind} here" + "Clear filter".

## Publishing and the "N updated" pill

Home keeps no cards of its own. After `feed.publish` succeeds the composer calls `onPublishResult`, and Home asks the
stream to `restartAndReveal(cardId)`: trim the infinite query to its first page, refetch, then focus and scroll to that
card (or the first). The pill is the same call with no card id. `FeedStream` pins `asOf` to when the first page last
landed (later than the server's own pin, so the count can only under-report) and polls `feed.newSince` every 60 s and
on window focus; the stream itself no longer refetches on focus, because that would refresh every loaded page and leave
the count measured from a stale pin. The pill floats over the stream's top edge in a zero-height live region: nothing
moves when it appears.

## Rail

"Your work" is `feed.getPage({ view: "needs-you", limit: 3 })`: the top of the Needs-you view, so the two cannot
disagree. Each row links to its task, project, job post, guild or the events page.

## Introduce yourself

`IntroduceYourself` asks `feed.intro()` (`{ show }`) and renders nothing while that loads or if it fails. Either button
calls `feed.dismissIntro()` and hides the card; "Write an introduction" first opens the composer on the introduction
(`requestCompose({ introduction: true })`). The two procedures arrive with the backend lane, so the client reaches
them through one typed seam (`introduce-yourself.tsx`); on a router without them the answer is NOT_FOUND, read as
"nothing to show".

## Hydration (walkthrough W-L3)

The walkthrough saw an intermittent dev hydration mismatch at `HomePage > FieldNoteComposer > form[data-prompt="moved"]`
on a first Home load. The dashboard layout passes the server's session to `SessionProvider`, so the composer IS in the
server HTML. Its first render reads props only: prompt from `mode`/`taskId`, empty words, PUBLIC, no attachment, ids
from `useId`; it restores no draft (there is no saved-draft feature) and reads no storage, `Date` or random value
during render; `SetupPrompt` reads `sessionStorage` only in an effect. `page.hydration.test.tsx` pins that: it renders
Home to a string with no storage, then hydrates it with something stored under every key, and fails on any recoverable
error or hydration log (mutation-checked: a render-time `localStorage` read in the composer turns it red). It does not
reproduce the walkthrough's warning, so that one is unexplained: a browser extension that injects into forms or
textareas before hydration (password managers, grammar checkers) is consistent with "intermittent" and with a diff at
the `<form>`, but is unconfirmed. Trigger: if it recurs, re-run in a clean browser profile and read the `+`/`-` lines
of React's diff for the attribute or child that differs.

## Cold-start row data source

No API reports "sectors with content" (`taxonomy.getAll` lists terms, not usage), so the chips are the sectors on
the cards already loaded (`sectorsSeen`, via `FeedStream`'s default end for `home`). Those are by construction
sectors with content the reader can see.

## Guard copy kept (verbatim, exempt from "Just enough")

`RecordNotes` keeps both lines the copy lane ruled must stay: the stream carries PROPOSAL and EVENT_SCHEDULED cards
("Proposals remain proposals until the recorded process resolves them. Events are shown as scheduled, not as
attendance or consent.") and FUNDING_PROGRESS / MEMBER_JOINED cards ("Participation is not proof of ownership.
Governance credentials, project utility, and economic rights remain separate, reviewable records."). They sit in
the rail at lg+ and above the stream below lg, opened by the same double rule that ends the stream; tag pages mount
the same component.

## Deferred

- "Your work" runs its query on small screens too, where it is hidden. One cheap read; revisit with a media-query
  gate if the rail grows more reads.

## Feed | Market switch

Above the main column sits `HomeModeSwitch` (`components/market/home-mode.tsx`): a two-tab tablist whose state is `?mode=feed|market`.
The page only mounts the two panels and swaps the rail (`MarketMovers` instead of "Your work" and the record notes). Feed stays
mounted and `hidden` in market mode, so nothing refetches and no state is lost. Everything else about the switch (URL, remembered
choice, scroll per mode, prefetch) is in `components/market/AGENTS.md`.
