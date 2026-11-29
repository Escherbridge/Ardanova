---
type: reference
title: Metaphor bridges for ArdaNova writing
status: hypothesis
---

# Metaphor bridges

A bridge joins an ArdaNova subject to a domain a persona already lives in. Each row gives the two
domains, the insight the bridge carries, **where it breaks (must be said in the post)**, and the
literal core with the file that backs it. Citation keys are defined in [README.md](README.md).

Rules for using a bridge: the familiar domain is allegory and is framed as allegory ("think of...",
"it works like..."). Never invent a real co-op, allotment, congregation or member to carry it. The
"breaks" clause goes into the post, not just this file.

Strength: ★★★ = literal core is enforced in code and the bridge carries a real insight;
★★ = good insight, needs careful hedging; ★ = use sparingly.

## Organiser

| # | Bridge | Insight | Where it breaks (say it) | Literal core (file) | ★ |
|---|---|---|---|---|---|
| O1 | One member one vote ↔ a housing co-op general meeting | However much rent or labour you put in, you raise one hand. | A co-op AGM has articles of association and legal force; an ArdaNova vote is a record inside a project, not a legal resolution. | Ballot weight is the constant 1, never caller-supplied (GOV:79-80, :435). | ★★★ |
| O2 | Quorum floor ↔ "you can't hold the AGM with just the treasurer" | A percentage alone lets one person decide in a small group; a floor of two stops that. | Real quorum rules count people in the room; ArdaNova counts ballots cast by eligible members, and a tiny electorate falls back below the floor. | Quorum rounds up, plus `MinimumBallotsForQuorum = 2` (GOV:83, :764-770). | ★★★ |
| O3 | Separating money from voice ↔ a credit union, where savers with £50 and £50,000 vote alike | Capital and governance are two ledgers; mixing them is how capture starts. | A credit union is a regulated financial institution with real deposits; ArdaNova's economy is simulated and offers no deposits or returns. | One-vote ballot (GOV:435) and simulated economy (CFG; TERMS). | ★★ |
| O4 | Vote of record ↔ the minute book signed at the next meeting | A decision exists when it is written where everyone can find it. | Minutes are approved by people; an ArdaNova outcome is computed from the tally. | Outcomes resolve from the tally (GOV:741-742). | ★★ |
| O5 | Leftover `votingPower` column ↔ an old "founder's casting vote" clause still in the rulebook but never used | Dead rules in the book invite someone to revive them; tidy the book. | It is a column, not a rule: writes are refused (`ProjectServices.cs:1873`, `ProjectsController.cs:468`), so it is effectively always 0; tallies count ballot rows (GOV:730 `g.Count()`); API fields `VotingPower`/`TotalVotingPower` hold ballot counts, not weights (GOV:586, :596). | MEMBER:34; GOV:435, :730. | ★★ |

## Contributor

| # | Bridge | Insight | Where it breaks | Literal core | ★ |
|---|---|---|---|---|---|
| C1 | Credit to the doer ↔ the barn-raising ledger that names who hung which beam | Recognition should name the hands, not the host. | Barn-raising ledger history is unsourced here (source before use). Some tasks carry a reward field and cannot be claimed in one tap; only say "a help-wanted card you can claim in one tap carries no reward". | TASK_COMPLETED / MILESTONE credits the person who did the work (FEED:70); a rewarded task returns `PaidNeedsReadiness` (`TaskClaimRule.cs:35`); TERMS:49-51. | ★★★ |
| C2 | Help wanted card ↔ the sign-up sheet on the allotment shed door | Asking in public lets the right person pick it up without a gatekeeper. | Anyone can scrawl on a shed sheet; claiming here is checked by a rule (membership, task state). | `TaskClaimRule` (CLAIM); `canClaim` only on an eligible HELP_WANTED card (FEED:349, :358). | ★★★ |
| C3 | Song credits ↔ who wrote the bridge at band practice | Credit disputes come from fuzzy memory; write it down at the time. | Songwriting credit carries royalties; this carries none. | Task completion posts as a dated card (FEED:70). | ★★ |
| C4 | Positive-only signals ↔ applause, not heckling counts | Ranking on explicit positive acts rewards help, not provocation. | Applause is anonymous noise; here likes and shares count distinct people, and self-likes do not unlock reach. | Distinct non-author people, never counters (FEED:229-239). | ★★ |
| C5 | Visible XP that never votes ↔ a club long-service badge that carries no extra vote at the AGM | Recognition and voice are separate: a badge can be shown without weighting the ballot. | ArdaNova does show XP, levels, BRONZE-DIAMOND tiers and leaderboards; never say "no points table". | Tier from XP (`MembershipCredentialServices.cs:68`, `IXPEventService.CalculateTier`); new users start BRONZE (`UserServices.cs:61`); shown on `/people` (`ardanova-client/src/app/people/page.tsx:878-905`); `LeaderboardsController.cs`; ballot weight is the constant 1 and governance reads no XP or tier (GOV:79-80, :435). | ★ |

## Steward

| # | Bridge | Insight | Where it breaks | Literal core | ★ |
|---|---|---|---|---|---|
| S1 | Tally decides ↔ the returning officer who counts but does not vote | The record-keeper's job is to make the count visible, not to make the call. | A returning officer is a legal office; here the server computes the result. | Outcome resolved from tally (GOV:741-742). | ★★★ |
| S2 | One thread per discussion ↔ one minute book, not loose notes in five pockets | Scattered replies fork the record. | A minute book can be rewritten by a determined secretary; this is a rule in software. | Reply refused on a DISCUSSION envelope so there is never a second thread (FEED:65). | ★★ |
| S3 | Restored card keeps its date ↔ a newspaper correction printed under the original date | Restoring something should not dress it up as new. | A correction is public; a restored card is just shown again. | `createdAt` untouched on restore (FEED:185). | ★★ |
| S4 | Written rules ↔ the parish noticeboard's "rules for this board" card | Moderation is fairer when the rule is pinned up before the dispute. | Feed rules live in an engineering doc today, not a public page. | FEED (whole file, owner decisions recorded inline). | ★ |
| S5 | Decision log ↔ a ship's log | Write what happened and what was decided, at the time, in order. | A ship's log is a legal record; ArdaNova notes are not. | Pattern `decision-logs` (WRITING); proposals (GOV:64). | ★★ |

## Wary neighbour

| # | Bridge | Insight | Where it breaks | Literal core | ★ |
|---|---|---|---|---|---|
| W1 | Feed that does not rank by watching you ↔ the village noticeboard | The board does not move your notice down because you lingered on someone else's. | The noticeboard has no order at all; ArdaNova's feed does order by what you follow and the tags of things you chose to like or write. And it still counts views (unused for ranking). | The feed quality signals have no field for views, dwell, negative reactions (FEED:242-243); affinity inputs (FEED:256-259; RANK). | ★★★ |
| W2 | Feed card shows percent only ↔ the church roof thermometer poster | The public card shows progress, not donors. | Only the feed card. Project members see an itemised backer list with each USD amount (name only if the backer opted in, else "Anonymous backer"); non-members see backer count and total. Simulated economy. Sponsor-adjacent: counsel. | Feed metadata `{"percent":N}` only (FEED:58-62); `ProjectTokensController.cs:339-375`. | ★★ |
| W3 | Affinity from your own acts ↔ the librarian who remembers what you borrowed, not where you stood in the aisle | Using what you chose is different from watching how you hesitate. | A librarian forgets; the ranker reads your latest 200 engagements. | FEED:256-259. | ★★ |
| W4 | View counter still ticking ↔ the turnstile at the library that counts heads but feeds nothing | Admit the counter exists even when it decides nothing. | It is a stored per-post number, not a door. | `viewsCount` still counted by `PostService`, nothing ranks on it (FEED:243). | ★★ |
| W5 | Not an endless scroll ↔ a weekly parish newsletter | A finite read ends; an infinite one is designed not to. | ArdaNova's signed-in home is a feed you can keep scrolling; do not over-claim. | Home is the feed (REVIEW B-H4). | ★ |

## Local producer

| # | Bridge | Insight | Where it breaks | Literal core | ★ |
|---|---|---|---|---|---|
| P1 | Simulated economy ↔ a farmers' market practice day with play tokens | You can rehearse the rota and the pricing talk without anyone's rent at stake. | A practice day ends; nobody knows yet if or when the simulation becomes real, and that needs counsel. | `Mode: Simulated`, checkout off (CFG); TERMS. | ★★★ |
| P2 | Governing a shared kitchen ↔ commons grazing rights (stints) | A shared resource survives when use is counted and rules are agreed by those who use it. | Stints as legal property rights: source before use. Nothing in ArdaNova creates such rights. | One-vote proposals (GOV:64, :435). | ★★ |
| P3 | Project loop ↔ the season: plan, plant, review, replant | Iterating is normal; a project can be revised or stopped. | Seasons force a deadline; projects do not. | Iterate step on the project edit page (`ardanova-client/src/app/projects/[slug]/edit/page.tsx:13`). | ★★ |
| P4 | Help wanted ↔ "hands needed Saturday" on the market noticeboard | Ask for help in the open, with a clear task. | Scope it: a help-wanted card you can claim in one tap carries no reward; tasks with a reward field are not claimable in place (`TaskClaimRule.cs:35`). Never describe rewards. | HELP_WANTED card (FEED:349, :358); CLAIM. | ★★ |
| P5 | Honesty box ↔ records that are not rights | A record of who took what is useful even when it enforces nothing. | An honesty box holds real coins. | TERMS:50-51 ("A record here is not a promise..."). | ★ |

## Referrer

| # | Bridge | Insight | Where it breaks | Literal core | ★ |
|---|---|---|---|---|---|
| R1 | Inviting someone ↔ bringing a dish to a potluck, not a plus-one to a timeshare pitch | Invite people to something that already works, with nothing hidden. | A potluck has no terms of use; this does, and sign-in is Google-only. | Google is the only provider (AUTH); TERMS. | ★★★ |
| R2 | Vouching ↔ proposing a member at a club, not a chain letter | Vouching works because nobody is paid per head. | ArdaNova has referral codes, and a schema with XP and "equity" reward fields; rewards are paused. Until the owner removes or rules on them, this bridge cannot claim "nobody is paid" — GATED. | `ReferralSchema.ts:15-17`; `routers/referral.ts:111-124` (claim refused). | ★ |
| R3 | One honest sentence ↔ recommending a plumber | You recommend what you would stand behind in six months. | Nothing. Use it plainly. | Simulation line from TERMS. | ★★ |
| R4 | Claim invites switched off ↔ the spare key you have not cut yet | Do not hand out a key to a door that is not fitted. | It is configuration, not a lock; the flag reads true but is inert. | CFG `ClaimInvites`; REVIEW B-H5. | ★ |
| R5 | Five-a-side ↔ anyone can turn up, but the team picks its own captain | Open entry, member-run decisions. | Joining a project is not open to everyone; projects have members. | Member-scoped votes (GOV:64). | ★ |

## Token sceptic

| # | Bridge | Insight | Where it breaks | Literal core | ★ |
|---|---|---|---|---|---|
| T1 | Simulated economy ↔ Monopoly money at a board-game café | The numbers are real enough to learn from and worth nothing outside the game. | Monopoly will never become real money; ArdaNova's plan says it might, and that future is unresolved and needs counsel. | CFG; TERMS; `conductor/product.md` "How value moves". | ★★★ |
| T2 | Money not buying votes ↔ building societies before demutualisation | Members held one vote regardless of balance. | History unsourced here (source before use). Building societies held real deposits; ArdaNova holds none. | GOV:79-80, :435. | ★★★ |
| T3 | Records are not rights ↔ a cloakroom ticket | A ticket proves something was handed in; it does not make you owner of the cloakroom. | A cloakroom ticket does get your coat back; an ArdaNova record guarantees nothing. | TERMS:49-51. | ★★ |
| T4 | Who holds the keys ↔ a club treasurer with the safe combination | Custody is a person or system you must trust; name it. | Custodial accounts are off; nobody holds member funds today. | `EnableCustodialAccounts: false` (CFG). | ★★ |
| T5 | Loyalty points ↔ XP, levels and tiers | Badges can drift into currency; watch for that. | XP, levels, BRONZE-DIAMOND tiers and leaderboards exist and are shown; they do not touch a ballot. Say both. | `MembershipCredentialServices.cs:68`; `people/page.tsx:878-905`; `LeaderboardsController.cs`; GOV:435. | ★ |
