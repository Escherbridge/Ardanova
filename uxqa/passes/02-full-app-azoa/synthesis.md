---
type: UX Pass Synthesis
pass: "02-full-app-azoa"
phase: A
timestamp: "2026-12-02"
---

# Synthesis: pass 02 Phase A (full app, economy still simulated)

Deployed commit `b5df17bb` (main `25fbdc82` plus later). 10 personas seeded, 39 counted runs, 79 routes probed signed-out and as a member, 42 of 64 pages reached in a browser. Quality bar: `C:/Users/atooz/.gemini/UI-UX-guidance.md`. IDs T1..T26 refer to `triage.md`.

## Metrics

| Measure | Result | Target | |
|---|---|---|---|
| Gold, Phase A (latest strict result per task, FEATURE_ABSENT excluded) | 4 of 7 = 0.57 (event, guild, keyboard-reach, honest balance pass; project+photo, post-opportunity, screen-reader vote fail) | 0.80 | FAIL |
| Gold tasks FEATURE_ABSENT | find-nearby-work, denied-location-recovery | excluded | listed |
| New HIGH | 4 (T1 to T4) | 0 | FAIL |
| Friction per journey | 3.62 (141 points over 39 runs; Lena 5.9, Miriam 6.0, Ivo 3.3, Joao 2.7, Hana 2.0, Chidi 1.0, Tomas 0.7, Amara 0, signed-out 0) | no baseline (pass 01 was a different scope: 28.1) | recorded |
| Dead / rage clicks | 5 / 0 | | |
| Workarounds | 2 | | |
| Console errors | 41 (mostly tRPC mutation logs from T1/T7 and `/chats` realtime) | | |
| axe violations | 37 (serious/critical on 9 routes) | | |
| Probe coverage of existing routes | 79 of 79 = 1.00 | 0.95 | PASS |
| 5xx | 1 (`/api/ready` 503, T21) | 0 | FAIL |
| Auth leaks | 0 (signed-out member routes 307 to sign-in; non-admin admin routes 307 to /dashboard) | 0 | PASS |
| Browser route coverage | 42 of 64 pages (0.66). Unvisited: invest, invest/success, shop/*, admin/*, dashboard/create, tasks/[id], tasks/[id]/commerce, credentials/[id], people, studio, tag/[tag], auth aliases. Money/admin ones are Phase B by design. | | |
| 375px | `/portfolio` scrolls sideways (393); 73 of 234 controls under 44px on /opportunities | | T4, T14 |

Smoke: guard OK; seed `SEEDED 10`; 10 of 10 sessions valid; project create no longer 500s (it succeeds), but `feed.publish` then fails (T7). Strings frozen into `uxqa/study.md` goldTasks (apply control is "Send application"; vote gate copy; event detail "Saturday, December 12, 2026, 7:00 PM - 8:30 PM MST", which also clears the #100 non-UTC regression in the America/Denver zone).

## Lens 1: usability

The core organiser journey has three silent failures in a row. Lena can create a project, but the photo step errors with no cause (T1), the default-on stake box blocks Next with a sentence nobody understands (T6), and the success panel says it "could not be posted to the feed" (T7). Her next job, recruiting, fails invisibly: the role she posts is a 404 to everyone else until the project is published, and nothing on her page says so (T3). Joao could not find it until a second step publishing the project was run by hand. A new member's first chance to belong is also a dead end: Miriam was accepted and still cannot vote (T2). Form validation is native-only or generic (events, opportunities, T13). What works well: event scheduling (right weekday, time and zone, one row on double click), guild announcement reaching a second member in one reload, the keyboard drawer.

## Lens 2: accessibility

Strong base: landmarks, one h1 per page, no unnamed controls on nine routes in the tree-only sweep, a working skip link, visible focus ring on every Tab stop, drawer Escape and focus return. Gaps: unnamed progress bars (24 nodes on /governance), an unlabeled file input (critical), invalid `dl` markup, 4.21:1 contrast on /events (T16); 13 route groups with a default title (T11); soft 404s that tell assistive tech the page loaded fine (T10); a route announcer that lags one navigation and focus left on body after navigation (T24); a disabled Save button that drops out of the tab order (T12); no status text after Apply/Post update.

## Lens 3: mobile (375px first)

The bottom nav is the only primary nav and sits last in the DOM, so a keyboard user on a phone needs 227 Tabs on /dashboard (T12). Money pages overflow sideways (T4). Tap targets: 73 of 234 controls on /opportunities and 155 of 246 on /dashboard are under 44px (T14). Slow network: first opportunity card at 4.3s with no skeleton (T23); /portfolio is blank until about 1.2s then grows 20% (T4). Zoom 200%: the long-name guild page is 3265px wide (T13), otherwise the event and guild forms held up.

## Lens 4: information architecture

Tasks hang off projects, but `/tasks/create` greets a poster with "You need a project to add a task" (T18); roles are children of projects with inherited visibility the UI never explains (T3); `/settings/verification` is reachable only inside the Settings nav that `/settings` redirects past, and the global sidebar and user menu omit it; three labels for one action (T18); governance proposals live inside the project tab and the `/governance/[id]` URL redirects there. Near-me, place, skills tree and images are not yet shipped, so discovery today is text search over 44+ cards.

## Lens 5: trust and clarity

The "PRACTICE MODE: NOTHING HERE HAS REAL VALUE" banner on every money page is the right honesty. It is undercut by operator codes printed to members (`LIVE_BANK_PAYOUT_CREDENTIALS_PENDING`), "Mint signed access link", "AZOA account" wording (T4, T8), by "Not available" beside "$0.00" (T4), by an attested member told "Finish setting up your account" and "Identity verification isn't available yet" (T8), and by a project header showing "$9,720 of $27,000" over a tab that says it takes no funds (T9). The treasury policy percentages are readable by any member (T15). Signed-out visitors cannot see what a project is (T22).

## Lens 6: consistency across feeds (owner: uniform on the Opportunities pattern)

All feed pages already share `FeedLayout`, `PageHeader` and `FilterBar`/`FilterChip` (`components/ui/filter-bar.tsx`). The cards do not: each page hand-rolls its `<article>` (about 130 lines each), and a second system (`FeedCardFrame`) serves home and tag.

| Feed | Card (file:line) | Divergence from Opportunities (`app/opportunities/page.tsx:777`: avatar + poster + time, type badge, h3, 2-line description, skill badges, icon meta row, outline "View opportunity" button, `border-b-2`) |
|---|---|---|
| Events | `app/events/page.tsx:727` | date block replaces avatar, no poster, own "Filters" toggle with expandable panel |
| Guilds | `app/guilds/page.tsx:644` | `size-12` avatar, 3-line description, rating, own Filters toggle |
| Governance | `app/governance/page.tsx:763` | close to reference, adds unnamed `Progress` bars (a11y), tabs |
| Projects | `app/projects/projects-browser.tsx:483` | `h2 text-2xl font-black`, `p-4 sm:p-6`, two-column grid with side panel; heaviest |
| Tag, Home | `components/feed/feed-card-frame.tsx` | separate system: meta row, reason line, counters + one action, `border` not `border-b-2` |
| Tasks | `app/tasks/page.tsx:887` | table (`min-w-[800px]`) and kanban, no cards |
| People | `app/people/page.tsx:146` | `Card`, sub-tabs |

Proposal (T5): one `components/feed/feed-item-card.tsx` (props `href, title, description, kind{label,variant}, author?, timestamp?, tags?, meta[{icon,text}], action{label,href}, leading?, footer?`) rendering the Opportunities frame, plus one `FeedFilterToolbar` (`search, chips, activeCount, onClear`) so the Filters toggle exists once. Adoption order: Governance, Guilds, Events, Opportunities (becomes the first consumer), Projects, then People; Tasks keeps a table variant; Tag/Home stay on `FeedCardFrame` unless the owner wants those unified too. Dependency: the 44px hit-area fix (T14) and the `Progress` label (T16) land in the shared card once, not five times. #109 should be read against this plan before more per-page card work lands.

## What this pass could not say

Phase B (testnet money, escrow, receipts, treasury) is gated and was not run. Photo, place and skills UI do not exist yet, so their friction is unmeasured; near-me gold is FEATURE_ABSENT. Contrast at 4.21 was measured by axe; the Tomas "failed read" branch could not be forced from the UI. T1 cause (storage not configured) is inferred from the error text.

## Owner cleanup list (nothing was deleted)

Projects `uxqa-p2 Tool Hall` (now published) and `uxqa-p2 Hall project`; opportunity `uxqa-p2 Hall volunteers` (one application from qa-nearby-joao); proposal `uxqa-p2 Open Proposal`; events `uxqa-p2 Hall meetup`, `uxqa-p2 edge past-date`; guild `uxqa-p2 Hall guild` (slug starts `uxqa-p2-llll...`) and its update `uxqa-p2 Meetup on Saturday 12 December`; the earlier partial attempts of Lena's project create may have left draft duplicates titled `uxqa-p2 Tool Hall` (check /projects as qa-organizer-lena).
