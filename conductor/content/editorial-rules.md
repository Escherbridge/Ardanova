---
type: guideline
title: ArdaNova editorial rules
status: active
---

# Editorial rules

Applies to every reader-visible ArdaNova text: notes, patterns, news, page copy, meta descriptions,
`llms.txt`, social posts and newsletters. Citation keys: [../personas/README.md](../personas/README.md).

## 1. Allegory is framed as allegory
Metaphor bridges ([../personas/metaphor-bridges.md](../personas/metaphor-bridges.md)) are signposted
("think of", "like a", "imagine"). A familiar domain is never presented as a real member, group or
place using ArdaNova. Say where the bridge breaks, in the post.

## 2. Nothing invented
No invented members, communities, pilots, partners, quotes, testimonials or statistics. "A situation
like this" examples are labelled as illustrations. Named people and historical claims carry a source.

## 3. The economy is simulated, and the post says so
Today `Azoa.Mode` is `Simulated`, `BaseUrl` is empty, custodial accounts and funding checkout are off
(CFG). Any piece that mentions money, funding, sponsors, balances, ARDA or tokens says in its first
screen: "ArdaNova's economy is a simulation; no real money moves" (or equivalent, matching TERMS).

## 4. Never securities language (counsel gate)
Nothing may describe membership, credentials, tokens, ARDA, contributions or sponsorship as
securities, shares, equity, ownership stakes, profit shares, dividends, returns, yield or investment,
or promise any future value. Do not quote, link or paraphrase
`documentation/ARDA NOVA - Whitepaper.txt` (it says the opposite of TERMS). Any piece touching what a
sponsor or worker receives, or the planned real-value economy in `conductor/product.md`, is **GATED:
counsel review** before drafting goes public.

## 5. Claims match the code, with a citation
Every product claim in a draft carries a file citation in the brief or review notes (not in reader
text unless it helps). If the code is weaker than the sentence, change the sentence. Examples of
claims that pass: "one member, one vote" (GOV:79-80, :435); "the feed has no field for views or dwell
time" (FEED:242-243).

## 6. Off or inert features are not described as available
Adding funds / on-ramp, claim invites, cash-out, custodial wallets, credential tiers, Nova AI and
partner-commons sync are not described as available. `OnRamp` and `ClaimInvites` read `true` in the
repo default but are inert without a transport (REVIEW B-H5); verify production values with the owner
before writing either word.

## 7. Honest disclosure of what is still counted
When writing about privacy or ranking, disclose: `viewsCount` is still counted (FEED:243); ranking uses
follows, guilds and interests inferred from your own engagements (FEED:256-259); sign-in uses Google;
the `votingPower` column exists but does not affect ballots (MEMBER:34). Never "we track nothing".

## 8. No drafting residue
No notes-to-self, "as verified on <date>", "remain exact without inventing...", internal codenames,
TODOs or review references in reader-visible text or metadata.

## 9. Calls to action only to things that work
CTAs point to working routes: sign in with Google, contact, a note or pattern. Not to add funds,
claim, wallets, referral rewards or waitlists that do not exist. Referral rewards are paused in code
(`ardanova-client/src/server/api/routers/referral.ts:111-124`) and the schema carries an
`equityRewarded` field: never mention referral rewards.

## 10. Useful without signing up
Prefer pieces that help any group govern shared resources well. Product mentions are evidence, not
the point.

## 11. Voice
Plain, specific, short sentences. No tricolon padding, no "honest commons do not run on illusions"
aphorisms, no "heroic" or "fiercely". One concrete screen, rule or number per piece.

## Pre-publish checklist
- [ ] Persona and bridge named in the brief; bridge framed as allegory; "where it breaks" is in the text.
- [ ] No invented people, groups, pilots, quotes or numbers; every outside claim sourced.
- [ ] Money mentioned? Simulation line on the first screen.
- [ ] Search the draft for: security, securities, share(s), equity, stake, profit, dividend, return, yield, invest, own(ership), payout, earn. Each hit removed or cleared by counsel.
- [ ] Whitepaper not quoted or linked.
- [ ] Each product claim has a file citation in the brief; re-checked against current `main`.
- [ ] No off/inert feature described as available (on-ramp, claim invites, cash-out, tiers, AI, sync).
- [ ] Privacy/ranking claims carry the disclosures in rule 7.
- [ ] No drafting residue in body, title, description, JSON-LD or `llms.txt`.
- [ ] Every CTA and internal link clicked on the live site and works.
- [ ] Status in the calendar is READY, or its gate is closed with a recorded decision.
