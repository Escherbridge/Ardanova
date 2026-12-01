---
type: reference
---

# components/projects

The project page's tabs and the forms behind them. The page itself is `src/app/projects/[slug]/page.tsx`.

## Project page

SR-03 Phase 3, Lane H. Plan: `conductor/tracks/mvp-readiness-loop_20261026/SR-03-PHASE3-PLAN.md` §1.

- **Feed is the first tab and the default.** It shows the composer (team only), then `FeedStream scope="project:{id}"`.
  The scope names the project **id**: the API resolves it by id (FeedService `FeedScopeKind.Project`), and a slug
  would 404.
- **Light header:** status, title, the lede (`projectLedeOf`, moved here from Overview so it shows once), the tag
  chips, the creator and Edit/Publish, and Follow. Funding, metrics, credentials and the commerce notice render
  where they did; money copy is untouched.
- **Tags** (`projectTagsOf`): the API's derived `hashtags` (`#sector`, `#type`, from .NET `ProjectHashtagDisplay`)
  then the free `tags` column (the hashtags that resolved to neither), canonicalised with the same rule as post
  copy and deduped, each a `/tag/x` link. Legacy free text that is not a tag (`community garden`) stays as a plain
  chip rather than a dead link.
- **`?tab=` deep links** (`projectTabFrom`): a known tab opens itself, `?tab=updates` opens Feed, `?proposalId=`
  without a tab opens Proposals. Picking a tab writes `?tab=` with `history.replaceState` (no navigation, no RSC
  request; Next syncs it into `useSearchParams`). A picked tab holds only for the URL it was picked on, so an in-page
  link such as a DISCUSSION card's Reply (`?tab=comments`) still switches tabs.
- **Leading cards** live in the page, above the tab switch, keyed by project id: a just-published post survives a
  tab switch, and in-app navigation to another project does not carry it over. A saved ask (same id) moves to the
  top rather than appearing twice; once the stream carries a leading post, its copy shows in that place
  (`components/feed/AGENTS.md` §FeedStream).

## Edit form

`project-edit-form.tsx`'s one hashtag field sends `hashtags`, which .NET treats as a FULL REPLACEMENT of
`categories`, `projectType` and `tags` (`ArdaNova.Application/Services/Implementations/AGENTS.md` §Project hashtags).
Final-review H1: it used to prefill from `hashtags` alone, which never carries the free `tags` column, and send it on
every save, so editing a title wiped every free tag.

- **What the field shows = what the write replaces** (`projectHashtagFieldOf`): the derived `#sector`/`#type` chips
  plus the free tags, canonical and without `#` (one form for state, chips, duplicate checks and the request body;
  taxonomy slugs are uppercase codes, so suggestions are canonicalised too).
- **Sent only when edited.** `hashtags` goes on the request only when the list differs from the prefill (order
  included: the first PROJECT_TYPE tag wins). Omitted, the API leaves all three columns alone.
- **Legacy text no hashtag can spell** (a custom "Other" category such as `Community Garden`, free text with a space)
  shows as a fixed chip and is never sent. Decision: the API carries those tokens over on a hashtags write, because
  they were never in the field to remove; removing one is not possible from this form (trigger to revisit: an owner
  asks to drop one).
- A tag-shaped custom category (`Solar`) is already a `#solar` chip; an edited save re-resolves it, so it moves from
  `categories` to free `tags` unless it names a SECTOR. Nothing is lost, but `?category=Solar` stops matching it.
- Over 10 chips (possible on an older project) blocks an edited save with an error rather than letting the API drop
  the extras.

## Updates folded into Feed

The Updates tab is gone and `updates-tab.tsx` is deleted (plan §8-7: two update writers, the composer wins). It is
folded rather than kept as a read-only view because every row it wrote (`ProjectUpdate`) is already projected into
the feed as a PUBLIC `PROJECT_UPDATE` card (`ArdaNova.Application/Feed/AGENTS.md` §Mapping), so a filtered view
would only repeat the stream. Its delete control never fired for a stored row (it compared against the optimistic
row's placeholder id), so nothing reachable was lost. The Overview tab no longer mounts the old field-notes list
either: that was a second composer and a second list of the same posts. The final join deleted that list
(`ProjectFieldNotes`, `FieldNoteCard`), its `post.getProjectFieldNotes` read and the
`project.createUpdate/getUpdates/deleteUpdate` procedures. The .NET routes and the API client's wrappers for them
stay (`ProjectUpdate` rows still project into the feed).

## Follow

`useProjectFollow` (`project-feed.tsx`) is the one state behind two toggles: the header button and every card's
subject chip on this project's stream.

- Readers who can follow: signed in, and known to be off the team. Until the member list answers, neither the button
  nor its `getMyFollowState` read happens, so a member never sees Follow flash.
- **Serialized optimistic toggle.** A click shows at once, in the header and on every cached feed card of this
  project (`setQueriesData` over all `feed.getPage` caches, so Home's cards agree too). Requests run in click order,
  so the server ends on the last click; only the latest click may restore state when the API refuses.
- **One state, handed to the stream.** `FeedStream`'s `following` prop (keyed by `feedSubjectKey`) wins over its own
  per-card optimistic override, so the page passes `{ "project:<id>": follow.following }` and a header change after a
  chip tap shows on every chip with no remount (the old `streamKey` workaround is gone; the final join added the
  prop). A chip on another project or a guild goes through the shared `lib/feed/use-subject-follow.ts`, the same
  dispatch Home and tag pages use, and keeps the stream's own optimistic state.

## Proposals and the feed

`proposals-tab.tsx` puts a proposal in the feed in two places, both through `feed.publish` (kind `PROPOSAL`).

- **Publish a draft** carries the "Post to the feed" checkbox (default on, `usePostToFeed("PROPOSAL")`). The proposal's own
  publish runs first; the post follows; the proposals list refreshes only once that step has settled, so a failed post
  keeps the draft's row on screen with "Published. It could not be posted to the feed." and Try again / Continue, and the
  draft's Publish is disabled meanwhile (the server already published it).
- **Share to feed** on a published proposal (ACTIVE, PASSED, REJECTED, EXECUTED, EXPIRED) for the project's members. A
  draft or cancelled proposal is never offered: the server refuses it (422).
