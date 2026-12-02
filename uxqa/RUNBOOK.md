---
type: UX Study Runbook
title: "ArdaNova UX study runbook"
description: Rolling state of the study - newest block first; one block per pass with its recorded verdict.
---

# UX study runbook

Newest block first. Each pass appends one block; nothing here is deleted.

## Pass 02-full-app-azoa, Phase A - 2026-12-02 - CHANGES_REQUESTED (draft verdict)

- **Deployed commit:** b5df17bb (guard OK, key qa-ardanova-a876ca12); 10 personas seeded, 39 counted runs, 79 routes probed.
- **Exit checks:** gold 4/7 = 0.57 (2 FEATURE_ABSENT excluded), 4 new HIGH (T1 upload fails, T2 vote dead end, T3 hidden role from a draft project, T4 /portfolio overflow + operator codes), probe coverage 1.00, 1 5xx (/api/ready), 0 auth leaks, friction/journey 3.62, browser coverage 42/64.
- **Findings:** 26 triaged (4 HIGH, 14 MED, 8 LOW) in passes/02-full-app-azoa/triage.md, each with file:line and a fix. No code changed in this lane.
- **Owner priority:** uniform feeds on the Opportunities card; extraction plan T5 in synthesis.md.
- **Plan fixes landed here:** gold URL predicates now exclude /create; apply control is "Send application"; study.md goldTasks replaced by the Phase A set.
- **Harness notes:** run with UXQA_PLAYWRIGHT=<abs path to a playwright index.mjs> (worktree has no .omc/qa-harness); MSYS_NO_PATHCONV=1 under Git Bash; post-create a role is invisible to others until its project is published, so prebake must publish the fixture project; flows and sidecar captures live in passes/02-full-app-azoa/{flows,extras}.
- **Next:** fix lane (order in verdict.md), re-observe T1-T4/T6-T9, adversarial review; Phase B stays gated (G1-G7, node live testnet).
- **Phase B part 1 (2026-12-02):** register/attest OK for 6 personas; link blocked at money.createHandoff (400 after the adapter input fix); see phase-b-part1.md. Handoff begin is limited to 3 per hour per member.
- **Cleanup:** owner list of uxqa-p2 rows is at the end of synthesis.md; nothing deleted.

## Ready member: first-party claim (G-18, AN-1 live check) - procedure written 2026-11-30, NOT YET PERFORMED

Why: every seeded persona lacks an AZOA custodial account, so each money page shows
"Finish setting up your account to continue." and the "ready" payout branch (the reduced
four-field status `available`, `opened`, `readyToReceive`, `statusMessage`) is unverified live.
A partner cannot create a person's payout account (AZOA 403 `account_holder_required`), and AZOA
answers "no account" as HTTP 404, null code, message `TENANT_NOT_FOUND: ...`. ArdaNova cannot
automate the claim; a human acting as the member does it first-party. Persona: `qa-ready-member`
(email `qa-ready-member@qa.ardanova.test`, undeliverable, so no email path is used).

**Environment:** only the QA deployment guarded by `deploymentKey=qa-ardanova-a876ca12`, and only
the AZOA TEST node its backend points at, Stripe TEST mode, test bank details. Never a live key,
never a live node, never a real person's details.

Operator steps (one time; the check below is what proves it took):

0. Seed: `node uxqa/adapter/adapter.mjs guard` must print `OK`; then
   `node uxqa/adapter/adapter.mjs seed uxqa/passes/00-setup/personas.json uxqa/.secrets/sessions.json`
   (`SEEDED 2`). This sets `emailVerified` on `qa-ready-member` (handoff begin refuses an unverified
   email). It cannot set `azoaAvatarId`: that is an AZOA-issued identifier bound by ArdaNova when
   the node reports identity ready.
1. Prerequisite, verify before claiming: as an admin open `/admin/kyc` and find `qa-ready-member`.
   If its binding reads "not bound", the handoff cannot begin (the backend refuses without
   `azoaAvatarId`): stop, do not edit the database, and escalate to the AZOA owner (spec AS3
   risk: ready branch stays unverified and D10 is blocked).
2. Sign in as the member in a headed browser: load the `qa-ready-member` cookie from
   `uxqa/.secrets/sessions.json` into a Playwright context (the adapter `link` command refuses by
   design). Do not print or copy the cookie value.
3. Open `/portfolio/withdraw`. In "Secure account access" press "Continue secure setup". The node
   reports delivery `operator_stub` (no email is sent), so press "Mint signed access link" and open the
   signed ride-along link it shows. Keep the link private; it is a credential.
4. On the AZOA test node page the link opens, act as the account holder: accept the account
   claim, grant ArdaNova permission, and complete payout setup with Stripe test bank details
   (this is the step a partner is refused, hence first-party).
5. Return to `/portfolio/withdraw` (the return address is set by the backend). Confirm it took:
   the page no longer says "Finish setting up your account to continue." and shows the cash-out
   form enabled. A granted permission alone does not prove the bank destination is ready.
6. Prove it: `UXQA_CHECK_BASE=https://ardanova-client-production.up.railway.app node --test uxqa/checks/02-ready-payout.check.mjs`.
   Test 1 passes only when the destination read is exactly the four fields with `opened`,
   `readyToReceive` and `available` true and the form is enabled; test 2 confirms a no-account
   member (`qa-uxqa-smoke`) still sees setup-needed. Before the claim, test 1 fails with
   "Operator step missing: claim the AZOA account ... see uxqa/RUNBOOK.md".
7. Record below: date, deployed commit, test result, and the restart observation.

After every deploy, re-run step 6 (the sessions last 7 days; re-seed when expired).

**Handoff restart on the test node (input to `handoff-restartable`):** NOT OBSERVED. Code reading
only: `AzoaAccountHandoffService.BeginAsync` accepts an optional `requestId`, the client has a
resend action, and the UI offers "Start new setup" after expiry or decline, but whether
AZOA accepts a fresh handoff for the same member after a decline or expiry is unproven. While
performing the claim, the operator should (a) let one handoff expire or decline it, (b) start a
new setup request, and (c) record here "restart accepted" or the refusal code and message.
Decline only a throwaway request; do not decline the one that will be claimed.

## Pass 01-cash-out-edges (genuine re-run) - 2026-10-26 - CHANGES_REQUESTED

- **Deployed commit:** 3423b5d (client); 44 runs (36 UX + 8 probe), 14/53
  routes, real tRPC traffic (tokenBalances.getArdaBalance x46 etc.).
- **Exit checks:** gold 1/4 (see-balance 1.00 — predicate too loose, see
  harness notes; add-funds/withdraw/sell-units 0.00 under the economy gate),
  friction/journey 28.11 (first real baseline: 1012 points, 283 console
  errors, 30 axe violations), 7 HIGH of 25 findings (S-01..S-25), review
  APPROVE, coordinator re-run GREEN (vitest/tsc/build all exit 0).
- **Fixes shipped (4 commits, engineering-verified, UX re-observation
  pending):** c347787 fake-$0 killed ("-" loading / "Not available" error via
  readFigure), honest cash-out gate copy; 29d65bb add-funds not-open vs
  transient-failure states + "Use a dot for cents"; 1a5fe14 setup-gating,
  drawer focus (onOpenAutoFocus=focusFirstNavigationLink — straight from the
  keyboard persona), operator-jargon purge, 5xx no longer mapped NOT_FOUND,
  route titles; 5fc7d30 same gating on /dashboard/profile + behaviour tests
  with mutation checks.
- **Open HIGH:** S-04 ROOT-CAUSED = owner-gated commerce migration never run
  on released Postgres (42703 column f.awardAmountAtoms missing) — ledger
  P7-15, blocks all project routes; S-05 signed-out home has no money entry
  (P8-13).
- **Persona refinement:** cast validated by a real run; Gus's fixture STILL
  belongs in prebake (two passes running); Ben's amount audit retargets to
  enabled surfaces; gold-see-balance predicate must require the numeric
  figure; attempt() needs an isDisabled precheck; a funded persona is missing
  study-wide (seed cannot grant balances).
- **Next:** re-run this scenario against the fixed build (gold predicate
  tightened first); creator/invest lane blocked on P7-15; then project
  discovery / evaluate-before-commit.

## Pass 01-cash-out-edges - 2026-10-26 - CHANGES_REQUESTED

- **Deployed commit:** d5031cd (client), BFF Staging, azoa-api main@500ce8fb
- **Exit checks:** gold 0/4 (no lane had a session), friction/journey 1 -> 15
  (all friction sits on the sign-in wall, not comparable), new HIGH: 2 open
  (F1 no pre-auth money entry, F2 no public project preview), coverage 2/53,
  review APPROVE, coordinator re-run GREEN (590/590, tsc 0, build 0).
- **Ledger:** FIX 3 shipped (commits 0a79d90 wordmark role=img + mobile
  primary nav, ca1be70 sign-in names the return destination, 3254a81
  regression checks); RESEARCH_QUESTION 12 (pre-auth findings carried).
- **Structural blocker (fixed):** adapter seed read personas.json as a bare
  array; the plugin writes {personas:[...]}. Fixed + plugin uxSession now
  preflights the session before launching a browser (10 leaked chromium
  processes reaped). All 12 personas seed: SEEDED 12.
- **Top friction routes:** / and /auth/signin (the wall; everything else
  unreached).
- **Persona refinement:** cast kept as designed; Gus's fixture-creation moves
  to prebake; Hana gets an independent sub-goal; add a keyboard-only 390px
  persona; Ben/Dina's holdings-dependent cases flagged to the owner (seed
  cannot grant holdings).
- **Next:** RE-RUN 01-cash-out-edges with sessions (this run counts for
  nothing); after a genuine run: project discovery / evaluate-before-commit
  (F2, F5).

## Study setup - 2026-10-25 - PARTIAL (blocked on client deploy)

- Scope requested: financial side - cash out / withdraw, wallet balances,
  funding settlement surfaces; hunt edge cases on the released environment.
- Release state at setup: BFF deployed `dcdb0f6` (Staging, economy=disabled);
  client deploy RED - `npm error notarget azoa-sdk@^0.4.0` (publish of
  azoa-sdk 0.5.0 from oasis-sleek/sdk/azoa-wallet requires `npm login`);
  the serving client is still the July build without /api/health identity.
- Guard proven 2026-10-26: `OK https://ardanova-client-production.up.railway.app
deploymentKey=qa-ardanova-a876ca12` (client deployed e54e9c9 after the
  azoa-sdk publish + builder-platform lockfile regen; adapter guard also OK,
  reporting the served commit).
- Adapter smoke: DONE 2026-10-25 - `node uxqa/adapter/adapter.mjs seed
uxqa/passes/00-setup/personas.json uxqa/.secrets/sessions.json` (persona
  `qa-uxqa-smoke`) -> `SEEDED 1`. `node -e "console.log(JSON.parse(require(
'fs').readFileSync('uxqa/.secrets/sessions.json','utf8')).length)"` -> `1`.
  Session-check (fetch `/api/auth/session` with the minted cookie) ->
  `SESSION_CHECK status=200 id=qa-uxqa-smoke
email=qa-uxqa-smoke@qa.ardanova.test` / `SESSION_CHECK_OK`. Re-ran seed a
  second time: still `SEEDED 1`, one DB row (idempotent upsert by id, no
  duplicate). The mint is a pure `node:crypto` re-implementation of
  `@auth/core/jwt.js` `encode()` (A256CBC-HS512, alg "dir") run inside the
  container over `railway ssh`; the standalone build's node_modules does not
  carry `@auth/core`/`jose` as externals, so those can't be `require`d
  in-container - verified byte-compatible by round-tripping a locally-minted
  token through the real `decode()` before relying on it, then proven against
  the live deployed `/api/auth/session`. `link <handle>` refuses
  (`REFUSED link requires app support`, exit 2): Auth.js here is JWT
  cookie-only and there's no app route to hand a human a URL that sets an
  HttpOnly session cookie, and adding one is out of this adapter's partition.
- ux-lib smoke: DONE 2026-10-26 - flows/smoke/setup-smoke.mjs as qa-uxqa-smoke
  against the live client -> `{"outcome":"COMPLETED","pageViews":2,
"axeViolations":1,"friction":1}` with trace.zip in
  passes/00-setup/runs/qa-uxqa-smoke--setup-smoke/.
- ux-report: DONE - `ux-report.mjs 00-setup` wrote ux-report.json (gold checks
  idle in setup, as expected). gold-tasks check: all four tasks valid, no
  problems.
- SETUP COMPLETE. NEXT: pass `01-cash-out-edges` (fix-committing allowed;
  hooks: afterFix=git push origin main, waitDeploy=wait-deploy.mjs; launches
  after the azoa authoritative sweep frees local CPU).
