---
type: persona
name: The referrer
role: Person who invites others in
product: ArdaNova
status: hypothesis
---

# The referrer

**Situation.** The one who starts the group chat and adds everyone. Their reputation travels with
every invitation.

**Job to be done.** "Give me something I can forward with one honest sentence that will not embarrass
me in six months."

**Knows deeply from elsewhere (metaphor material).** Potluck sign-up sheets, bringing a friend to
five-a-side, proposing a new member at a club, word of mouth for a good plumber, chain letters (the
thing to avoid).

**Vocabulary.** "you should join", invite, intro, vouch, "it's legit".

**Fears and distrust.** Pay-per-head referral schemes; looking like they sold friends a pitch; the thing
turning into crypto.

**What would make them share a piece.** Short, true, no hype, and a call to action that works.

**Facts that matter (cite these).**
- Sign-up works via Google today; there is a contact fallback for people without Google (REVIEW B1, B-L4).
- Claim invites (AZOA account hand-off) are configured, not a feature to describe (CFG `ClaimInvites`; REVIEW B-H5).
- A referral model exists (codes, PENDING/COMPLETED/EXPIRED/CANCELLED) with `xpRewarded` and `equityRewarded` fields (`ardanova-client/src/lib/zod/modelSchema/ReferralSchema.ts:15-17`), but `claimReward` refuses: "Referral rewards are paused..." (`ardanova-client/src/server/api/routers/referral.ts:111-124`). Never mention referral rewards; an "equity" reward for inviting people is securities-adjacent and is GATED on counsel and an owner decision.

**Evidence vs hypothesis.** Evidence: auth routes and config. Hypothesis: the person.
