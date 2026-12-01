---
type: reference
---

# components/feed/composer: the one composer ("everything is a post", slice S6)

Plan: the unified-feed plan (§Target design, §Posting) and the UI study §4.4. The public component is
`FieldNoteComposer` in `../field-note-composer.tsx`; this directory holds its parts. Every write is ONE call,
`feed.publish`; the server derives author and audience and owns the card, so the client never builds a card.

| File                       | Role                                                                                          |
| -------------------------- | --------------------------------------------------------------------------------------------- |
| `composer-kinds.ts`        | Update / Ask / Share / Introduction, `SHARE_KINDS` (labels, create pages), `FEED_KIND_LABELS` |
| `kind-picker.tsx`          | "What are you posting" radiogroup (roving tabindex, arrows wrap, Home/End)                    |
| `object-picker.tsx`        | Searchable listbox of my things (kind + title) and the "Create new…" links                    |
| `use-share-candidates.ts`  | The "mine" reads behind the picker (below)                                                    |
| `audience-chip.tsx`        | One chip (button + listbox) for a note's audience; option descriptions carry the sentence     |
| `publish-error.ts`         | `describePublishError`: one plain sentence per status                                         |
| `compose-request.ts`       | `requestCompose()` and `#compose`: open and focus the mounted composer                        |
| `hashtag-textarea.tsx`     | The writing surface + inline `#` listbox (takes a `placeholder`)                              |
| `hashtag-suggestions.ts`   | Pure: the `#fragment` at the caret, ranking, insertion                                        |
| `use-composer-subjects.ts` | Projects and guilds I belong to (the note's "Attach") and a project's askable tasks           |
| `published-card.ts`        | Legacy builder of a client-side card; no longer used by Home (see Deferred)                   |

## Props

```ts
interface FieldNoteComposerProps {
  projectId?: string; // fixes the note to this project; offers Update and Ask only
  projectStatus?: string; // a DRAFT project says "Anyone can read it once the project is published."
  guildId?: string; // fixes the note to this guild; Update only
  mode?: "note" | "help"; // "help" (or a taskId) opens expanded on Ask
  taskId?: string; // fixes the task an ask names (work-item modal); pass projectId too, for the task's title
  author?: { id: string; name?: string | null; image?: string | null }; // the launcher's avatar
  onPosted?: () => void; // after every successful publish
  onPublishResult?: (result: FeedPublishResult) => void; // the host owns refetching; without it the composer invalidates feed.getPage/newSince itself
  onPublished?: (card: never) => void; // never called: kept so older mounts type-check
}
```

- **Home:** bare, with `onPublishResult` -> `streamRef.restartAndReveal(result.cardId)`.
- **Project page / work-item modal:** no `onPublishResult`, so a publish invalidates the feed queries and the stream
  shows the server's card. The modal opens the composer expanded (`taskId`).

## What each kind sends

| Kind         | `feed.publish` input                                                                                  | Audience                                |
| ------------ | ----------------------------------------------------------------------------------------------------- | --------------------------------------- |
| Update       | `{ subjectKind: "NOTE", content, visibility, projectId? \| guildId? }`                                | the chip (narrowed by `audienceWithin`) |
| Ask for help | `{ subjectKind: "TASK", subjectId, ask: true, content }` (one of my open tasks)                       | the task's own; shown read-only         |
| Share        | `{ subjectKind, subjectId, content? }` for project, task, job post, event, guild, proposal, shop item | the object's own; shown read-only       |
| Introduction | `{ subjectKind: "MEMBER", content }` (offered only after `requestCompose({introduction})`)            | everyone signed in                      |

- An object's audience is the object's: the server only lets a request narrow it, so the composer states it
  ("Visible to: ...") instead of offering a choice it would ignore. It is known only where the list says so (a DRAFT
  project -> project members); otherwise it reads "whoever can see the {kind}". The publish response's `audience`
  is announced after posting.
- Submit label is verb + object ("Post update", "Ask for help", "Share project"). A disabled submit points at its
  reason through `aria-describedby` ("Write something first", "Pick something to share first", "Pick a task first").
- Failure keeps the draft and the sheet; the notice is `describePublishError` (403/404/422/429/401/400 each map to
  a sentence; a 422 appends the server's sentence only if it reads like prose). 429 needs `error.data.retryAfterSeconds`;
  today the router does not carry `Retry-After`, so it falls back to "in a few minutes" (see Deferred).
- "What moved?" / "What's stuck?" / "Who can help?" are rotating placeholders of the Update field, never types.

## "Mine" reads behind the picker

| Kind      | Read                                                                                             |
| --------- | ------------------------------------------------------------------------------------------------ |
| Project   | `project.getMyMemberships`                                                                       |
| Task      | `task.getMyTasks` (assigned to me, not COMPLETED); with a fixed `projectId`, that project's only |
| Job post  | `opportunity.getMyOpportunities`                                                                 |
| Event     | `event.getMyEvents` (organizer)                                                                  |
| Guild     | `guild.getMyMemberships`                                                                         |
| Proposal  | `governance.getMyProposals`                                                                      |
| Shop item | `product.getByProjectId` per project of mine (first 20); no member-wide product read exists      |

Only the kinds the open picker needs are read (Ask reads tasks; Share reads all; Update reads projects and guilds
for "Attach"). A list that fails shows "Your list didn't load", never "nothing here".

## Focus and open

Collapsed launcher (avatar + "Post an update", 44px). Opening hands focus to the radiogroup's tab stop. A `#compose`
URL (the mobile bar's Post target), `requestCompose()` (empty state, intro card) and the launcher all open it.
`useComposeRequests` keeps its handler in a ref so a `#compose` URL does not re-open the sheet after Cancel.

## Hashtag suggestions

- Source: `taxonomy.getAll` (SECTOR and SKILL terms), read the first time a `#` is typed, then cached.
- Spelling: `sectorTag(slug)`; fragment detection mirrors `hashtag-tokens.ts` / `Hashtags.cs`.
- Keyboard: ArrowUp/Down move, Enter/Tab accept, Escape closes until a new `#`. Focus stays in the textarea
  (`aria-activedescendant`); a polite live region says how many tags were found.

## Deferred

- **"Edit your ask" is gone.** `feed.publish` is idempotent per task: asking again updates the card and answers
  `Updated`, announced as "Already in the feed — your note was added." Trigger: a need to edit the words of an
  earlier ask (needs an edit endpoint).
- **Ask lists my assigned tasks**, not every unassigned task of a project (the old picker). Trigger: members
  asking for help on tasks nobody holds yet; add `task.getAll({ askable })` per project beside the picker.
- **429 minutes:** the router (`server/api/routers/feed.ts`) and `ApiResponse` drop the `Retry-After` header.
  Carry `retryAfterSeconds` in the TRPCError `cause`/data and `retryAfterSecondsOf` starts using it.
- **`published-card.ts`** (`feedCardFromPost`) has no caller on Home and `components/feed/index.ts` still re-exports
  it; remove both together. The project page still passes `onPublished`/`leadingCards` (its own file).
- **Shop items** have no create page, so no "Create new…" for them.
