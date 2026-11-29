---
type: plan
title: ArdaNova editorial calendar
status: proposed
---

# Editorial calendar: 14 briefs, ranked by value

Ranked by: usefulness to any group governing a shared resource, strength of code backing, and risk
(lower is better). Citation keys: [../personas/README.md](../personas/README.md). Bridges:
[../personas/metaphor-bridges.md](../personas/metaphor-bridges.md). Every piece passes
[editorial-rules.md](editorial-rules.md) before publishing. Internal links are existing slugs in
WRITING. No dates are assigned; publish in rank order as gates clear.

---

### 1. Why a quorum needs a floor, not just a percentage — READY
- **Persona / bridge:** Organiser / O2 (AGM with just the treasurer).
- **Thesis.** A percentage quorum in a small group lets one person decide alone, which is how capture starts quietly. A floor of two ballots on top of the percentage fixes it, and any group can adopt the rule tomorrow.
- **Facts:** quorum = share of eligible members rounded up (GOV:764); `MinimumBallotsForQuorum = 2` applied on top (GOV:83, :764-770); tiny electorates fall back below it (GOV remarks at :766-770).
- **Links:** `/patterns/records-of-resolutions`, `/patterns/what-belongs-in-the-minutes`.

### 2. One member, one vote, in the code — READY
- **Persona / bridge:** Organiser, Token sceptic / O1 (housing co-op general meeting), T2 (building societies).
- **Thesis.** Money and voice are two ledgers, and keeping them apart is the oldest co-op rule. Here is where ArdaNova fixes a ballot's weight at one, and the one leftover column we still have to tidy.
- **Facts:** GOV:79-80, :435; `votingPower` exists (MEMBER:34) and is ignored by the ballot; simulation line (CFG; TERMS).
- **Links:** `/notes/separating-contribution-ledgers-from-governance-votes`, `/patterns/two-records-one-agreement`.

### 3. What our feed counts, and what it is forbidden to count — READY
- **Persona / bridge:** Wary neighbour / W1 (village noticeboard), W4 (turnstile).
- **Thesis.** Ranking on watching (views, dwell, negative reactions) is a design choice, and so is refusing it. We list what the ranker reads, what it cannot read, and the counter we still keep.
- **Facts:** FEED:242-243; affinity inputs FEED:256-259 and RANK; `viewsCount` still counted (FEED:243); Google sign-in.
- **Links:** `/notes/ownership-without-surveillance`.

### 4. A rule for any shared kitchen, tool shed or plot: write the use rule before the dispute — READY
- **Persona / bridge:** Local producer, Steward / P2 (grazing stints), S4 (noticeboard rules card).
- **Thesis.** Shared resources fail when the rule appears after the argument. Pin the rule, record who decided it and how, and review it on a date; ArdaNova's proposals are one way to hold that record.
- **Facts:** proposals as vote of record (GOV:64); outcome from tally (GOV:741-742). Product mention is secondary.
- **Links:** `/patterns/decision-logs`, `/patterns/articles-of-incorporation`.

### 5. The secretary should not decide: separating the count from the call — READY
- **Persona / bridge:** Steward / S1 (returning officer).
- **Thesis.** When the person who records is also the person who rules, trust erodes. Let the tally decide and the steward publish it.
- **Facts:** GOV:741-742; one thread per discussion (FEED:65).
- **Links:** `/patterns/what-happened-what-was-decided`, `/patterns/directors-minutes`.

### 6. Credit the hands: recognising work without a league table — READY
- **Persona / bridge:** Contributor / C1 (barn-raising ledger), C5 (volunteer roll).
- **Thesis.** Recognition should name who did the work, and recognition must never become voting weight. ArdaNova credits the doer on completion and shows XP, levels and tiers; none of it touches a ballot.
- **Facts:** FEED:70; FEED:229-239; XP, tiers and leaderboards shown (`MembershipCredentialServices.cs:68`, `ardanova-client/src/app/people/page.tsx:878-905`, `LeaderboardsController.cs`); ballot weight fixed at 1 (GOV:79-80, :435). A help-wanted card you can claim in one tap carries no reward (`TaskClaimRule.cs:35`); never describe task rewards.
- **Must not:** say "no points table", "nobody is paid" or "pays nothing".
- **Links:** `/patterns/readable-record`, `/notes/a-record-is-not-a-right`.

### 7. Asking for help in public: the shed-door sign-up sheet — GATED (verify prod)
- **Persona / bridge:** Contributor, Local producer / C2, P4.
- **Thesis.** A public ask lets the right person pick up the job without a gatekeeper. Here is how a help-wanted card and its claim rule work.
- **Facts:** CLAIM; FEED:349, :358.
- **Gate:** confirm the task-claim flow is live on production; scope every statement to "a help-wanted card you can claim in one tap carries no reward". Rewarded tasks (`TaskClaimRule.cs:35`, `PaidNeedsReadiness`) are not described; their EquityReward field is on the owner-decision list.
- **Links:** `/patterns/problem-intake`.

### 8. What "simulated" means on ArdaNova today — GATED
- **Persona / bridge:** Token sceptic, Local producer / T1 (board-game money), P1 (market practice day).
- **Thesis.** Every balance on ArdaNova is a simulation; no money moves and no record is a right. We say exactly which switches are off, and what we will not say until a lawyer has read it.
- **Facts:** CFG lines 26-41 (`Mode: Simulated`, `BaseUrl` empty, custody and checkout off); TERMS:45-50.
- **Gate:** verify production config with the owner (the repo default has `OnRamp.Enabled` and `ClaimInvites.Enabled` true; production may differ).
- **Must not:** describe `OnRamp`/`ClaimInvites` as on or as coming soon; preview the planned economy.
- **Links:** `/notes/a-record-is-not-a-right`, `/terms`.

### 9. Restore, don't rewrite: corrections that keep their date — READY
- **Persona / bridge:** Steward / S3 (newspaper correction).
- **Thesis.** A group's record stays trustworthy when changes are visible and originals keep their date. Advice for any minute book, plus the small rule in ArdaNova's feed.
- **Facts:** FEED:185.
- **Links:** `/patterns/append-only-amendments-and-retractions`.

### 10. The thermometer poster: showing progress without showing donors — GATED
- **Persona / bridge:** Wary neighbour / W2.
- **Thesis.** A group can show how close a shared goal is without broadcasting who gave what. ArdaNova's feed card shows a percentage only; project members see an itemised list.
- **Facts:** FEED:58-62; members see each backer's USD amount, name only if opted in, else "Anonymous backer"; non-members see count and total (`ProjectTokensController.cs:339-375`); CFG; TERMS.
- **Gate:** counsel review (sponsor-adjacent).
- **Must not:** invite readers to fund anything.
- **Links:** `/notes/ownership-without-surveillance`.

### 11. Adjust or stop honestly: the project season — READY
- **Persona / bridge:** Local producer / P3.
- **Thesis.** Projects, like growing seasons, need a review point where stopping is a respectable outcome. ArdaNova's loop asks people to "adjust or stop honestly when evidence calls for it".
- **Facts:** `ardanova-client/src/app/page.tsx:74`; `ardanova-client/src/app/projects/[slug]/edit/page.tsx:13`; `conductor/product.md` "solutionary loop".
- **Links:** `/notes/solutionary-thinking-in-practice`, `/patterns/problem-intake`.

### 12. How to recommend a tool to your group without regretting it — GATED
- **Persona / bridge:** Referrer / R1 (potluck), R3 (plumber).
- **Thesis.** A good invitation names what works, what does not, and what it costs you. A checklist for vouching for any platform, ArdaNova included.
- **Gate:** owner decision on the referral schema (`equityRewarded`, `xpRewarded` in `ReferralSchema.ts:15-17`; rewards paused in `routers/referral.ts:111-124`). The piece cannot say "no one is paid to invite you" until rewards are removed or ruled on.
- **Links:** `/notes/a-record-is-not-a-right`.

### 13. Tiers are shown, never counted at the ballot — READY
- **Persona / bridge:** Token sceptic, Contributor / T5 (loyalty points).
- **Thesis.** Badges drift toward currency and then toward weighted votes. ArdaNova shows XP, levels, BRONZE-DIAMOND tiers and leaderboards, and the ballot reads none of them.
- **Facts:** `MembershipCredentialServices.cs:68`; `UserServices.cs:61`; `ardanova-client/src/app/people/page.tsx:878-905`; `LeaderboardsController.cs`; GOV:79-80, :435, :730; `votingPower` write-refused (`ProjectServices.cs:1873`, `ProjectsController.cs:468`).
- **Must not:** frame tiers as value, rights or rewards.
- **Links:** post 2.

### 14. What a sponsor does and does not get — GATED
- **Persona / bridge:** Token sceptic / T3 (cloakroom ticket).
- **Thesis.** A plain statement of what backing a project means on ArdaNova, written for a reader looking for the catch.
- **Gate:** securities counsel review of any copy about sponsorship, project tokens or ARDA (`conductor/product.md` "How value moves"); production values of `OnRamp` and `ClaimInvites` confirmed (REVIEW B-H5). Until then, nothing is drafted for publication.
- **Links:** post 8, `/terms`.

---

## Owner decisions blocking gated pieces
- Referral schema `equityRewarded` / `xpRewarded` (`ardanova-client/src/lib/zod/modelSchema/ReferralSchema.ts:15-17`; claim refused at `ardanova-client/src/server/api/routers/referral.ts:111-124`): remove or rule on with counsel. Blocks #12.
- Task `EquityReward` fact and escrow status (`ardanova-backend-api-mcp/api-server/src/ArdaNova.Application/Tasks/TaskClaimRule.cs:12, :35`): counsel-gated language; never described in posts. Blocks any claim beyond the one-tap scope in #6 and #7.
- Production values of `Azoa:OnRamp:Enabled` and `Azoa:ClaimInvites:Enabled`. Blocks #8 and #14.
- Counsel for sponsor-adjacent copy, including members' itemised backer view (`ProjectTokensController.cs:339-375`). Blocks #10 and #14.

## Not scheduled
- Claim invites / AZOA account hand-off, adding funds with a card, cash-out: features off or inert; revisit when production config is on and counsel has reviewed.
- Partner-commons ledger sync: no feature exists (REVIEW B-H1).
- Anything quoting the whitepaper: never.
