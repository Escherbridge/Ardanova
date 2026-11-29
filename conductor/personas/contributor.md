---
type: persona
name: The contributor who wants credit
role: Member who contributes work and wants it recognised
product: ArdaNova
status: hypothesis
---

# The contributor who wants credit

**Situation.** Does real work for a shared effort: fixes the website, runs the rota, builds the
shelves. Has seen credit go to whoever presented the work, or to nobody.

**Job to be done.** "Make what I did visible and attributed, without turning it into a points game."

**Knows deeply from elsewhere (metaphor material).** Band practice (who wrote which part), barn-raisings,
volunteer hour logs, open-source commit history, a sports club's volunteer roll, allotment work days,
the credits at the end of a school play.

**Vocabulary.** credit, shout-out, pick it up, "who's on it", done, help wanted.

**Fears and distrust.** Leaderboards that reward noise (ArdaNova has one: `LeaderboardsController.cs`); being paid in promises; their effort turned
into someone else's ownership claim; surveillance dressed up as recognition.

**What would make them share a piece.** It names credit honestly and does not promise money.

**Facts that matter (cite these).**
- A TASK_COMPLETED or MILESTONE card credits the person who did the work (FEED:70).
- Work is claimed from a HELP_WANTED card only when the claim rule allows it (CLAIM; FEED:349, :358).
- The economy is simulated; platform records "do not automatically create legal ownership, equity, or payment rights" (TERMS:49-50).
- Only a help-wanted card you can claim in one tap carries no reward; a task with a reward field returns `PaidNeedsReadiness` and is not claimable in place (`TaskClaimRule.cs:35`). That field is counsel-gated; never describe it.
- XP, levels, tiers and leaderboards exist and are shown (`ardanova-client/src/app/people/page.tsx:878-905`, `LeaderboardsController.cs`); they never touch a ballot (GOV:435).
- Never describe contribution as earning a stake, share, return or ownership.

**Evidence vs hypothesis.** Evidence: the role "Contributor" (`conductor/product.md`, User Roles); QA
segments `unverified-worker` and `verified-worker` (`uxqa/passes/01-cash-out-edges/personas.json`).
Hypothesis: motives, fears, sharing.
