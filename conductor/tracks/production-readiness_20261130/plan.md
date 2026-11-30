---
type: plan
track: production-readiness_20261130
status: planned
computed_at_commit: c7b01d2
---

# Plan: production readiness and dev completeness

Slices, file ownership, model tier, required flow tests and merge rule for each are in `metadata.json` →
`partitions.slices` (machine source of truth). The spec's gap IDs (G-xx) and questions (Qx) are referenced
here. Waves come from `depends_on`; the table below was derived at `c7b01d2`.

## Owner decisions, 2026-11-30 (see spec §0)

D-A: launch as a Colorado limited cooperative association (C.R.S. Title 7, Art. 58), pending formation and
counsel. D-B: keep an investor member class as a feature (investor naming kept, re-based onto real investor
shares; this supersedes any rename goal). Safe default unchanged: Simulated, every money switch off. Wave 1 is
untouched. New later-phase slices (Phase 5b) are blocked on owner question Q16 (investor membership at the
cooperative level, per project, or both) and counsel. Briefings, research for counsel and not legal advice, with
several statute points marked unverified: [cooperative blueprint](https://claude.ai/artifact/LowQyHCrVXw9osXUJYhfyp),
[legal launch path](https://claude.ai/artifact/1XJcGVW1d7tzZ3XtPd8cz1).

## Workflow for this track

1. **One lane per slice**, own worktree off `origin/main`, re-verify `owns` with a real grep first (HEAD moves).
2. Apply all changes, then **one sweep** at the end (tests/lint/typecheck for the tiers touched).
3. **Merge rule** (per slice in metadata):
   - `self_merge_on_green_sweep`: green sweep + recorded `/code-review` verdict → lane runs `gh pr merge --squash`.
   - `held_for_review` (every money-path and security slice): PR opened with green sweep; a **separate** review
     lane (`/security-review` and/or `/code-review high`, opus, prompted to refute) records APPROVE; the reviewer merges.
4. **After every deploy**: signed-in end-to-end QA via the `uxqa` adapter (`uxqa/adapter/adapter.mjs`,
   `wait-deploy.mjs`) over the flows the slice touched, plus the AZOA §21.4 flows (funding checkout, cash-out and
   payout setup). Verdict appended to `uxqa/RUNBOOK.md`.
5. **Phase boundary**: adversarial review of the whole phase diff (opus `critic` + `/security-review` when any
   money/auth slice landed), checked against `conductor/product.md`; one-line verdict recorded here.
6. Never: turn a money switch on, change AZOA, create Stripe objects, edit `gated-commerce-and-azoa-settlement/`.

## Waves at `c7b01d2`

| Wave | Slices | Gate to start |
|---|---|---|
| 1 | money-kill-switches, admin-ledger-guards, member-surface-honesty, quality-gate-truth, uxqa-ready-member, mcp-tool-authority, docs-truth | none (start now) |
| 2 | money-schema, observability, ci-gates, ops-restore-drill (need **ext:ops-migrations** merged); key-rotation-guard, release-mandate-client (need money-kill-switches); handoff-restartable (needs uxqa-ready-member); security-track-closeout (needs mcp-tool-authority) | dependencies merged |
| 3 | cashout-durable-record, disclosure-acks-server, hold-and-mirror-integrity, public-project-preview | money-schema merged |
| 4 | reversal-channel, ux-states-sweep, real-node-e2e-gate | wave 3 |
| 5 | track-reconciliation (integration slice) | everything |
| 5b | member-classes-and-patron-floor, patronage-ledger (needs track-reconciliation, money-schema), investor-share-rebase (after member-classes + disclosure-acks-server), retire-unit-market (after investor-share-rebase + patronage-ledger) | blocked on Q16 and counsel; not started by this track |
| 6 | legacy-signer-removal | owner answers Q11 |

## Phase 1: safety rails and honesty (2-3 days; wave 1)

Slices: `money-kill-switches` (held), `admin-ledger-guards` (held), `member-surface-honesty` (self),
`quality-gate-truth` (self), `uxqa-ready-member` (self), `mcp-tool-authority` (held), `docs-truth` (self).

Exit criteria:
- Base `appsettings.json` has sponsorship, sell-back, on-ramp, cash-out and claim invites **off**; each refusal is
  `payments_not_configured`; the staging Railway values are unchanged (verify with a read, do not edit).
- No admin route can record treasury inflow, index return, trust-protection payout or issuer-paid invoice with
  its switch absent (G-05/06/07); unbind refuses with open value (G-25).
- `/news`, `/notes`, `/patterns` follow the backend mode; `getArdaBalance` no longer answers 400 for a no-account member.
- `config.test.ts` passes locally and in CI; live-node E2E reports Skipped.
- A claimed-account QA member exists; the ready branch and the reduced four-field status are observed on the
  deployed build (G-18).
- Contract carries the partner identity and F-R5-1 clauses; orchestrator byte-copies it to AZOA.

Review: phase diff to `critic` (opus) + `/security-review`. QA: signed-in uxqa pass on money pages, no-account
and ready members. Verdict: _pending_.

## Phase 2: platform (3-4 days; wave 2) — starts when ops-migrations merges

Slices: `money-schema` (held, opus), `observability` (self), `ci-gates` (self), `ops-restore-drill` (self),
`key-rotation-guard` (held, opus), `release-mandate-client` (held, opus; **hard date 2026-12-23**),
`handoff-restartable` (held), `security-track-closeout` (held).

Exit criteria:
- One additive migration applied by migrate-on-deploy to staging; generated artifacts committed; CI assertion green.
- Every API request logged with a correlation id the BFF sent; no secret in logs; `/ready` shows pending migrations.
- Fresh-worktree typecheck clean; CI fails on unexpected skips; audits at high clean.
- Restore rehearsed into a scratch DB with time recorded; RUNBOOK has deploy/rollback/migrate/restore/money-off.
- Fingerprint mismatch with an open settlement parks and alerts instead of dispatching (G-10).
- Release mandate shipped (dark if AZOA route absent) before 2026-12-23 (G-11).
- P0 security tracks closed or descoped with citations (G-28).

Review: `critic` + `/security-review` on the phase diff. QA: uxqa after each deploy, plus a log check that
request lines appear. Verdict: _pending_.

## Phase 3: money durability (4-5 days; waves 3-4)

Slices: `cashout-durable-record` (held, opus), `disclosure-acks-server` (held), `hold-and-mirror-integrity`
(held, opus), `reversal-channel` (held, opus; built switched off).

Exit criteria:
- A cash-out in flight is a server record; a second withdrawal with a new key while one is open is refused (G-01, P5-30).
- Sponsorship requires a server-recorded acknowledgement of the current disclosure version (G-04).
- No orphaned node holds after an injected crash; the mirror never runs ahead of the node (G-08, G-09).
- Reversal design reviewed by `critic`; implementation recorded-and-alerted only while the switch is off (G-02, G-22).

Review: `/security-review` + `/code-review high` per slice, then `critic` on the phase. QA: signed-in cash-out,
sponsorship (Simulated, test key) and disclosure flows end to end. Verdict: _pending_.

## Phase 4: UX completeness and accessibility (4-5 days; waves 3-4)

Slices: `ux-states-sweep` (self; recompute owns with `/slice` at launch), `public-project-preview` (self, with
`/security-review` of the public projection). Apply `C:/Users/atooz/.gemini/UI-UX-guidance.md`.

Exit criteria: D7 and D8 in the spec: loading/empty/error states everywhere, no dead ends, public preview,
axe serious/critical zero, keyboard-only money flows at 390 px.

Review: designer pass + `/code-review`. QA: full signed-out and signed-in uxqa passes. Verdict: _pending_.

## Phase 5: release candidate (2-3 days; waves 4-5)

Slices: `real-node-e2e-gate` (self), `track-reconciliation` (self, haiku, integration slice).

Exit criteria: golden path green against a real local AZOA node with Stripe test mode; every track in
`tracks.md` closed, descoped or post-launch with an owner; RUNBOOK current-state block updated; the definition
of done (spec §1) checked item by item with evidence links.

Review: final `critic` + `/security-review` across the whole track diff. QA: full uxqa regression on the
release candidate. Verdict: _pending_.

## Phase 5b: cooperative model (blocked on Q16 and counsel; about 12-15 lane-days)

Slices (all `held_for_review`, `owns` = `{"confidence":"none"}`, file lists computed with `/slice` when each
starts): `member-classes-and-patron-floor` (opus, 3-4 days), `investor-share-rebase` (opus, 4-5 days),
`patronage-ledger` (opus, 3-4 days; needs counsel on Q17/Q21 but not Q16), `retire-unit-market` (sonnet, 1-2 days).
Order: member classes and patronage ledger in parallel, then investor share rebase, then retire the unit market.

Exit criteria: spec D13. Review: `critic` on governance and patronage design, `/security-review` plus
`/code-review high` on the investor-share and retire slices. QA: signed-in flows with the investor switch off
(everything refused, nothing recorded) and, in Simulated mode only, with it on. This phase is gated **before**
the Phase 6 real-money owner gate and is not part of the release candidate. Verdict: _pending_.

## Phase 6: owner gates (not estimated; not engineering defaults)

- Q11 answered yes → run `legacy-signer-removal` (ready).
- Q1-Q7, Q12-Q14, Q16-Q24 answered by owner/counsel → each answer becomes its own track; until then the safe defaults hold.
- **Cooperative model** (Phase 5b, spec D13) complete and counsel's answers on record before the next item is considered.
- **Real money** (live Stripe key on AZOA, any money switch on in production, `Azoa:Mode=Live`) is a separate,
  explicit owner authorisation with GC5 counsel approval on record. Out of scope here.

## Estimate

Phases 1-5 (release candidate, Simulated): about 16-20 lane-days; with parallel lanes, about 10-12 calendar days,
assuming ops-migrations merges within a day (AS1) and held slices get same-day review (AS10). Unchanged by the
2026-11-30 decisions.

Phase 5b (cooperative model): about 12-15 further lane-days, about 8-10 calendar days with two parallel lanes,
**after** counsel answers Q16 and the exemption/intermediary question. Total to a cooperative-model-complete
build, still Simulated: about 28-35 lane-days. Calendar time is dominated by counsel and formation (Q24), not
engineering. Real money is not estimated.
