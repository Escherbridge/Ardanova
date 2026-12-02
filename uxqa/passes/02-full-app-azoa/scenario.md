---
type: UX Pass Scenario
pass: "02-full-app-azoa"
scenario: "full-app-azoa"
timestamp: "2026-12-02"
status: PLANNED (no lane executed)
---

# Scenario: the whole app, and everything that touches AZOA

## Brief

Pass 01 looked at one slice (cash-out) while the economy was gated and found that no money job could complete. Pass 02 widens to every client route and treats AZOA as the centre of gravity, with mobile-first usability as the primary bar (375px touch first, then keyboard-only and screen reader). It is split in two because the product is mid-switch:

- **Phase A (runnable now, current main `25fbdc82`)**: all non-AZOA surfaces plus the honest behaviour of AZOA surfaces while the node is simulated.
- **Phase B (gated)**: the full money path on the real Algorand testnet with operator-attested test members. Not runnable until every gate below is true.

Quality bar: `C:/Users/atooz/.gemini/UI-UX-guidance.md` (clear purpose and primary action per screen, no explanatory copy where layout should explain, preserved keyboard and assistive access, verify loading/empty/error/disabled states).

## Inputs in this folder

`routes.json` (80 routes: 64 pages, 16 handlers; 34 AZOA-touching, 19 direct), `personas.json` (10), `gold-tasks.json` (23), `prebake.json`, `adapter-gaps.md`.

## Features landing around this pass (probe for presence, never fail on absence)

Each is a `FEATURE_ABSENT` check at lane start (a cheap probe of the route or control). Absent means the step is listed as not-yet-shipped and excluded from success rates; it never counts as a defect.

| Feature | In flight | What changes for UX |
|---|---|---|
| Uniform feeds modelled on Opportunities | #109 (tag feed only) + unscheduled | same card frame across feed, tag, projects, events; filter and density consistency |
| Redesigned project page | #106 merged, more pending | header, stats, tabs on 375px |
| Image uploads via private bucket | #107 (backend + `/api/media/[...key]`) | upload control states, presigned read, size/type errors, broken-image fallbacks |
| 3-tier skills taxonomy + custom skills | #110 (schema + seed) | skills picker depth on mobile, custom skill pending state |
| Geospatial plane, work mode, map, near-me | #108 (schema) | location permission denied path, address entry, map keyboard access, on-site/hybrid/remote filter |
| Real testnet node | node repo, PR 111 here | txids on receipts, confirmation latency states, attestation allowed in testnet practice |

## Lanes

Hard cap: **3 concurrent browser lanes** (owner machine). Probe lanes use no browser and may run alongside. Sonnet by default, haiku for low-literacy/impatient/probe, opus only for Tomas and Sven.

### Phase A

| Wave | Lane | Kind | Personas | Notes |
|---|---|---|---|---|
| A-0 | prebake + smoke | script | none | guard, seed 10, per-persona session check, freeze `(smoke)` copy in study.md goldTasks |
| A-1 | A5-probe-coverage | probe | qa-probe-reader | every route at signed-out / member / non-admin-denied; zero browser; runs first and alongside A-1 UI lanes |
| A-1 | A2-organize-and-create | ui-only | Lena | creates the fixtures other lanes consume |
| A-1 | A3-community | ui-only | Ivo, Miriam | creates guild, event, proposal; hand-off to Miriam inside one lane |
| A-1 | A4-keyboard-money-readonly | ui-only | Chidi, Hana | no dependency on fixtures |
| A-2 | A1-public-and-discovery | ui-only | Amara, Joao | consumes Lena's opportunity |

Max 3 UI lanes at once (A2, A3, A4 in A-1; A1 alone in A-2). A-1 ordering inside A3: Ivo creates the proposal before Miriam votes.

### Phase B (gated)

| Wave | Lane | Personas | Depends on |
|---|---|---|---|
| B-0 | adapter `seed --azoa`, chain verifier smoke | none | G1-G7 |
| B-1 | B1-verify-link-setup | Amara | B-0 |
| B-2 | B2-fund-and-buy | Tomas | B-1 pattern proven; prebaked minted project |
| B-2 | B4-task-escrow | Hana, Chidi | B-0 |
| B-3 | B3-sellback-cashout | Tomas, Chidi | B-2 outputs |
| B-3 | B5-ops-and-a11y-money | Sven, Miriam | B-2 txids |

Max 3 at once. After each Phase B lane the coordinator (not the agent) runs the verify blocks: `chain.mjs`, `rows`, Stripe test reads.

### Phase B gate (all required; checked by the B-0 script, which refuses otherwise)

1. AZOA node reports a live testnet mode (BFF economy state no longer `simulated`; `Azoa:Mode` Live) and `GET https://testnet-idx.algonode.cloud/health` is OK.
2. Reserve account funded above the pass budget (public balance read from the indexer).
3. ARDA genesis exists on testnet (asset id readable and non-zero).
4. Node `CustodialAccounts:CustodyMode` enabled for this environment.
5. PR 111 merged (practice includes testnet) so test attestation is accepted; otherwise gold-verify-attested is expected to fail with `TEST_VERIFICATION` and is recorded as a gate failure, not a defect.
6. Adapter gaps G1-G7 shipped and the study.md safety amendment merged.
7. Stripe test mode confirmed (`livemode=false` on every object touched).

## What every ui-only lane captures

Per run: trace.zip, per-step screenshots at the persona's viewport, and friction counters from `ux-lib`: dead clicks (target unchanged, no navigation/request), rage clicks (3+ in 1s), workarounds (pointer used by keyboard-only persona, URL typed, API used), abandonment (time limit or attempt budget), console errors (full text, deduplicated), failed requests (status, route), and axe violations per page (rule id, impact, selector, redacted). Extra captures for this pass: tap targets under 44x44 CSS px at 375px, horizontal scroll at 375px (`scrollWidth > innerWidth`), focus visibility, layout shift on money amounts, spinner longer than 3s without text, any money figure shown while its read failed, any simulated-chain wording on a live testnet. Probe lanes capture: status, redirect target, time, error body shape, auth leak (a member-only route returning content to signed-out), and non-admin access to admin routes.

## Edge-case hunt list (carried and new)

- Money honesty: unreadable balance never rendered as `$0.00`; "available" cash-out copy never contradicts the gate (pass-01 S-02); double-submit creates one row; `0`, `0.001`, `1,50`, `-1`, `1e9`, more than available.
- Verification wording: attested shows "Test verification", never plain "Verified" (#103); `link_code` never remains in the URL.
- Chain states: pending confirmation, indexer lag, failed opt-in retry, insufficient reserve, a receipt without a txid.
- Mobile: bottom nav vs system gestures, sticky submit hidden by the keyboard, drawer focus return, date/time pickers, long project titles, 375px tables.
- Images (when shipped): over-limit file, wrong type, upload interrupted, camera capture, alt text, slow presigned read, broken-image fallback.
- Location (when shipped): permission denied, typed address with no match, hybrid with two places, remote with a stale place, map keyboard operation, `qa-` accounts hidden on `/people`.
- Skills (when shipped): three-level picker on a phone, search within the tree, custom skill pending state, duplicate custom skill.

## Out of scope

Live (mainnet) anything; real KYC vendor flow (Identomat) and real people; Stripe live mode; the AZOA node's own admin console beyond the attestation door; `demo-*` and `solar-micro-grid-commons`; load/performance testing; full builds or test suites on the owner machine (CI and Railway decide).

## Exit checks for the pass

Phase A: gold >= 0.8 on its 9 tasks counting only present features; zero new HIGH; probe coverage of the 79 existing routes >= 0.95 with zero 5xx and zero auth leaks. Phase B: gold >= 0.8 on its 14 tasks AND every verify block agreeing; zero simulated ids on testnet; no money figure that disagrees between UI, DB and chain.
