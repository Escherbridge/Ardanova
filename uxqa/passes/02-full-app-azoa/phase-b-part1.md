---
type: UX Pass Phase B Part 1
pass: "02-full-app-azoa"
timestamp: "2026-12-02"
status: PARTIAL (link blocked at handoff begin; no-funds money walk done)
---

# Phase B part 1: seed `--azoa` smoke and no-funds checks

Gate state at start: node `blockchainMode=live`, `defaultNetwork=testnet`, custody Platform, BFF economy=testnet; reserve unfunded and no ARDA genesis (money-moving tasks not attempted). Guard OK (commit `708b467d`). Adapter G1-G7 merged from main (PR #114) into this branch.

## Seed smoke, per persona (counts only; no secrets printed)

| Persona | register | attest | link | Stopped at |
|---|---|---|---|---|
| qa-backer-tomas | ok | ok (until 2027-01-01) | FAIL | `money.createHandoff`: 400 (envelope), then 403 `setup_required`, then 429 |
| qa-worker-chidi | ok | ok | FAIL | `money.createHandoff` 400 BAD_REQUEST, moneyCode `definite`: "We could not confirm the result. Your saved request stays available." |
| qa-organizer-lena | ok | ok | FAIL | same 400 |
| qa-reader-miriam | ok | ok | FAIL | same 400 |
| qa-poster-hana | ok | ok | FAIL | same 400 |
| qa-operator-sven | ok | ok | FAIL | same 400 |
| qa-newbie-amara, qa-nearby-joao, qa-guild-ivo | not flagged for azoa in personas.json | | | skipped by design |

No persona linked, so the gold tasks that need a link (`gold-verify-attested`, `gold-link-azoa-account`, `gold-account-setup-wallet`) were NOT run. Per the brief, the failing step was captured and not worked around.

## The three unverified assumptions

1. **Register/attest wire shapes: VALID.** `AZOA-REGISTERED` and `ATTESTED ... until 2027-01-01` for six personas, idempotent on rerun ("already").
2. **tRPC batch envelope: wrong input for createHandoff (adapter bug, fixed).** `money.createHandoff` is a `subjectProcedure` (`ardanova-client/src/server/api/routers/money.ts:36-45,255`) and requires `{expectedSubject: <session user id>}`; the adapter sent `{json:null}` and got `expected object, received null`. Fixed at `uxqa/adapter/azoa-flow.mjs:55` with a regression test in `uxqa/adapter/test/guards.test.mjs` (10 of 10 pass). The envelope `{0:{json:...}}` itself is right.
3. **Claim token presence: UNVERIFIED, not reached.** The link cannot get to `readHandoffDelivery` because begin fails first.

## Further adapter and plan findings

- **Persona data:** `personas.json` listed `emailVerified` in keysUsed but no persona set it, so begin was refused with 403 `setup_required` ("Verify your email address first, then continue here."; `AzoaAccountHandoffService.cs:22`). Fixed: `"emailVerified": true` added to the six linking personas.
- **Rate limit:** handoff begin allows 3 per hour per member and 6 per minute (`ArdaNova.API/Middleware/ActorRateLimiting.cs:18-22`). Tomas hit 429 after probes, so budget one begin per persona per hour. Suggest `seed --azoa` continue to the next persona on failure (it stops at the first) and print the tRPC code and message in its ERROR line (today only `trpc <proc> failed (status N)`, which hid the cause for four probes).
- **`seed --azoa` needs absolute paths** under `railway run` (cwd `C:/tmp/rw-azoa`): relative paths fail with ENOENT.
- **Probable cause of the remaining 400 (unconfirmed):** after ensuring the member's own child account, the backend POSTs the node `/handoff` (`AzoaCustodialAccountGateway.cs:221-228`). The adapter notes say the node routes live on branch `feat/member-link-existing-account`, not node main. Needs the node owner. Side effect: `qa-worker-chidi` now has an `azoaAvatarId` (a BFF-provisioned child) and a wallet address while the other personas have null, so provisioning during begin is not consistent.

## Chain check (public indexer, read-only)

Chidi's custodial wallet (public address from the status read, `MFISSOHP...RZMRD45U`): the indexer answers "no accounts found". The account exists in the node, not on chain, because the reserve is unfunded. The UI nevertheless reports `walletReady: true` and `identityReady: true`. When the reserve is funded, rerun `accountFunded` from `uxqa/checks/chain.mjs`. No opt-in txid exists yet.

## Money pages with no funds (qa-worker-chidi and qa-backer-tomas, 375px, run `b1-money-walk`)

| Finding | Observed | Code and fix |
|---|---|---|
| Raw code instead of a next step | `/portfolio/add-funds` and `/portfolio/withdraw` render bare `SELECTION_REQUIRED` under the gate (both personas) | node `unavailableReason` reaches the SDK `MoneyGate` unmapped; `ardanova-client/src/lib/azoa-money/money-gate.tsx:11-31` handles only a missing reason and `PendingVendorCredentials`. Map any non-empty reason to a plain sentence or the next step. |
| Operator codes still on `/portfolio` | `LIVE_BANK_PAYOUT_CREDENTIALS_PENDING`, `IDENTOMAT_VENDOR_CREDENTIALS_PENDING` (T4 unchanged) | `components/portfolio/commercial-center.tsx:98` |
| Jargon unchanged | "Mint signed access link", "scoped ride-along link", "signed in to your own AZOA account" (T8) | `lib/azoa-money/access-step.tsx:329,333` |
| Verification page | "Couldn't confirm right now" for an attested member; no "Test verification" because unlinked | `lib/azoa-money/verification-status.ts:12`; recheck after link works |
| Banner | "TEST NETWORK: FUNDS HERE HAVE NO REAL VALUE." on every money page; no simulated wording | correct |

## To unblock

1. Node owner: confirm the handoff and link routes are live on `azoa-api-production` (what does `POST /api/user/accounts/<id>/handoff` answer?). If not, `gold-link-azoa-account` stays gated.
2. Fund the reserve and create ARDA genesis, then chain checks and the opt-in task become runnable.
3. Land the adapter fix (small PR from `uxqa/adapter-handoff-subject`), then retry one persona after the hourly quota resets.

## Retry after the node return-origin fix (deployed commit d325f417, adapter fix #120 merged)

| Step | Result |
|---|---|
| `azoa-link qa-worker-chidi` | `money.createHandoff` now succeeds (begin 400 root cause fixed). Next step fails: **`link-sign-in` 409 `CUSTODIAL_STATE_PRESENT`** |
| `azoa-link qa-organizer-lena` (one begin, to discriminate) | identical 409 `CUSTODIAL_STATE_PRESENT` |

Reading: begin provisions the member's own child custodial account (avatar + wallet + consent granted; `rows user-link` now shows an `azoaAvatarId` for both Chidi and Lena), and the node then refuses "link an existing account" because the member already holds custodial state. So the adapter's assumed order (pre-registered AZOA account, then link) cannot succeed once begin has run: the product's begin always provisions the child first (`AzoaAccountHandoffService.cs`, `ExpectedTargetAsync(create: true)`). Needs a decision from the node/BFF owner: either linking is allowed over an unused provisioned child (node side), or the link persona flow must be the claim path instead (member claims the provisioned child) and `gold-link-azoa-account` is redefined. I stopped here: no more begins were spent (Chidi and Lena each used 1 of 3 this hour besides earlier attempts; the other personas were not tried). No link, so `gold-verify-attested` ("Test verification") and `gold-account-setup-wallet` remain not run.

Chain: Chidi's wallet `MFISSOHP...RZMRD45U` still absent from the indexer (reserve unfunded); `walletReady:true` in the status read regardless.

### Money pages after #116 (qa-worker-chidi, 375px, live)

Raw codes are gone: add-funds and withdraw now say "Choose how you want to pay or get paid in Account setup, then continue." (names the next step); "Mint signed access link" became "Get a secure link"; payouts copy dropped "signed in to your own ... AZOA account" wording ("in your own AZOA account" remains); `/portfolio` no longer prints `LIVE_BANK_PAYOUT_CREDENTIALS_PENDING` or `IDENTOMAT_VENDOR_CREDENTIALS_PENDING`. Still open: `/portfolio` shows "YOUR BALANCE Not available" next to $0.00 totals; verification still says "Couldn't confirm right now" (account has `kycStatus: Unknown`, `unavailableReason: SELECTION_REQUIRED`). T4 (raw codes) and the SELECTION_REQUIRED finding are resolved by #116 as observed; the 375px overflow was not rechecked in this run (see extras `qa-worker-chidi--b1-money-walk`).

## Claim path (adapter PR #122: `seed --azoa --mode claim`, `azoa-claim`, `azoa-attest-claimed`)

Flow: `money.createHandoff` (member) -> operator reads the `operator_stub` delivery (requestId, targetUserId, claim token) -> `POST /api/user/claim` (sets a generated password for the provisioned child) -> `POST /api/user/handoffs/{id}/approve` -> operator attests the claimed child. One begin per persona (3/hour limit respected). Tests: `uxqa/adapter/test/guards.test.mjs` 13 of 13.

| Persona | claim | attest | status read afterwards |
|---|---|---|---|
| qa-backer-tomas | ok | ok (2027-01-01) | `ownership: claimed`, `kycStatus: Approved`, `kycReady`, `walletReady`, `ready: true`, `verificationSource: operator-attested`, `isTestVerification: true` |
| qa-reader-miriam | ok | ok | same shape |
| qa-poster-hana | ok | ok | not read |
| qa-operator-sven | ok | ok | not read |
Chidi and Lena stay the existing-account link cases for the node fix (`link-sign-in` over an unused child).

## No-funds gold results (claimed Tomas and Miriam, 375px; runs `b1-claimed-gold`)

| Gold | Result | Detail |
|---|---|---|
| gold-verify-attested ("Test verification") | FAIL (url, role true; text false) | The page says "Couldn't confirm right now / Identity verification isn't available yet." although `money.verificationRead` returns Approved + `isTestVerification:true`. Cause: `money.identomatSession` still reports `PendingVendorCredentials`, and `providerNotConnected` in `ardanova-client/src/lib/azoa-money/screens.tsx:~250` overrides an Approved account. Fix: ignore `providerNotConnected` when the account/read is already Approved. HIGH for this gold. "Never plain Verified": ok. |
| gold-link-azoa-account | N/A on the claim path | no `link_code` in the URL (ok); the account is claimed, not linked |
| gold-account-setup-wallet | FAIL (text false) | "Your account is ready." shows on `/settings/verification`, but `/portfolio/withdraw` shows "Cashing out is not available on this node yet" beside "Set up payout account" and "Set up your payout account before cashing out" (contradictory next steps); success text lives on a different page than the gold expects. Chain: wallet `QXTSL7X4...` (Tomas) and Chidi's are NOT on the indexer (reserve unfunded): `accountFunded` fails closed "account not found on indexer". Gate, not defect. |
| gold-optin-arda (UI part) | PASS (url/text/role) but see below | `$0.00` appears; chain opt-in not checkable (no ARDA genesis) |
| Money pages' next-step copy | PASS | no raw codes, no operator wording (`bad=[]` on portfolio, add-funds, withdraw, payouts); add-funds says "Adding funds isn't available yet." |
| Balance honesty | PASS | `/portfolio` YOUR BALANCE "Not available ... We couldn't read your balance just now. This is not a zero balance" matches the read: `tokenBalances.getArdaBalance` 400 "The platform unit has not been created on the node yet" (ARDA genesis missing). Copy says "couldn't read" when the truth is "not created yet" (minor). |

Side note: `money.identomatSession` returns a `signedAccessUrl` containing a short-lived token to any member read; it is a qa member link on a `.local` host, expired within 30 minutes, but it is a credential-shaped value in an ordinary query response worth a look by the owner.

## Existing-account link after the node fix (AZOA #53)

| Persona | Result |
|---|---|
| qa-worker-chidi | `AZOA-LINKED` on the first retry (17:03 UTC, one begin). `rows user-link`: `azoaAvatarId` = the registered account `ec5b5cf1...`, verificationLevel PRO. Status: `ownership: claimed`, `kycStatus: Approved`, `kycReady: true`, `verificationSource: operator-attested`, `isTestVerification: true`; `walletReady: false` ("The custodial wallet is not ready."), `walletId`/`walletAddress` null. |
| qa-organizer-lena | `AZOA-LINKED` (one begin). Same state. |

No `CUSTODIAL_STATE_PRESENT` and no refusal about the indexer not knowing a never-funded account, so no node log line was needed. The linked account has no wallet yet: wallet provisioning is the next (unexercised) step, and it is the one that needs the reserve.

UI for linked Chidi and Lena (375px): the verification card still reads "Couldn't confirm right now / We can't show your verification status right now" with no "Test verification" (gold-verify-attested FAIL, url/role true, text false). Second cause, same card: `unconfirmed: !read || Boolean(read.unavailableReason)` at `ardanova-client/src/lib/azoa-money/screens.tsx:~262` treats the wallet-not-ready reason as a failed verification read, although `kycStatus` is Approved. Together with the `providerNotConnected` override (above), an attested member never sees "Test verification". Fix both: derive the verification label from `kycStatus`/`isTestVerification` alone and keep wallet readiness in the account card. gold-account-setup-wallet: FAIL (no "Your account is ready", wallet not provisioned). Money pages: no raw codes.

Per-persona summary: Tomas, Miriam, Hana, Sven claimed and attested; Chidi and Lena linked and attested; Amara, Joao, Ivo not part of Phase B part 1 (no azoa flags).
