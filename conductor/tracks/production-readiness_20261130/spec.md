---
type: spec
track: production-readiness_20261130
status: planned
created: 2026-11-30
computed_at_commit: c7b01d2
owner_instruction: "apply any migrations or make any modifications needed in ArdaNova to get it production ready and dev complete generally (2026-11-30)"
---

# Production readiness and dev completeness (ArdaNova)

Owner instruction, 2026-11-30: "apply any migrations or make any modifications needed in ArdaNova to get it
production ready and dev complete generally". Nobody was interviewed. What could not be decided is recorded
in §6 (owner/counsel questions, each with a safe default that does not block engineering) and §7
(assumptions, each with its reversal cost).

**Going live with real money is out of scope.** This track ends at a release candidate that runs the
economy in `Simulated` mode with every money switch off by default, and an explicit owner gate (plan
Phase 6) for anything beyond that.

Evidence base: four read-only inventories taken today at `2e44d82` (client/BFF, backend/AZOA, crypto,
securities; IDs `CB-*`, `BE-*`, `CR-*`, `SE-*` below), the live Railway values read today, signed-in QA
today, `uxqa/RUNBOOK.md`, the integration contract, and AZOA's `marketplace-commerce_20261128` §21 and gate
GC5. File citations are re-checked against `c7b01d2` (current `origin/main`) where they changed.
Path prefixes: `B/` = `ardanova-backend-api-mcp/api-server/src/`, `T/` = `ardanova-backend-api-mcp/api-server/tests/`,
`C/` = `ardanova-client/src/`.

---

## 0. Owner decisions, 2026-11-30 (cooperative direction)

Two decisions arrived after the wave-1 slices were cut. They change the end state, not the safe default:
**the economy stays simulated, every money switch stays off, and nothing is offered for real until counsel
and a registered intermediary are in place.** Wave-1 slices are unchanged by them.

- **D-A.** ArdaNova will launch as a Colorado limited cooperative association (C.R.S. Title 7, Article 58).
  Owner: "leaning on that we are definitely launching as a Colorado cooperative association". Chosen direction,
  pending formation and counsel.
- **D-B.** ArdaNova keeps an investor member class as a feature. Owner: "for ardanova we want to have an
  investor member class and keep that as a feature".

Consequences (design direction; none is built by wave 1):

1. **Patron floor.** Patron members (workers, users, project founders) hold at least half of all voting power;
   one member one vote. The existing credential-based one-member-one-vote governance is the member vote.
   Governance code must represent member classes and enforce the floor on any vote where investor members also
   vote (§ 7-58-514: passes only with a majority of all votes and a majority of patron votes).
2. **Investor shares are securities.** Sold under an exemption (Regulation Crowdfunding through a registered
   funding portal or broker-dealer; Rule 506(c) accredited-only; a Colorado intrastate offering; Regulation A
   later). The cooperative securities exemption covers patrons only. So the `INVESTOR` holder class,
   `ProjectInvestment` records and the invest flow are **kept** (no renaming away) and re-based onto a real
   investor share: server-stored disclosure acknowledgement against a versioned text; per-investor limits and
   eligibility enforced in code (wire `FinancialAuthorizationPolicy.TryValidateFundingAuthorization`, already
   planned in `money-kill-switches`); a transfer lock for the required period; distributions capped by
   bylaws-configurable limits; investor return never fixed or guaranteed.
3. **Mechanics that do not carry over** and stay refused/off: platform-run buy-back of units, resale unlocked by
   project success, the automatic 50% "trust protection" payout, and the 8% pooled "index fund return". Wave 1
   already gates the last two; removal is now the intended end state (Q3, Q4 stay open only for counsel's
   confirmation). Buy-back and resale are removed by `retire-unit-market`.
4. **Patronage record.** Contributors' stake becomes a non-transferable patronage record, redeemable at face
   value at the board's discretion, not a tradable unit; contributor pay is in dollars. Design consequence, to be
   planned (`patronage-ledger`), not built now.
5. **ARDA.** It cannot remain a redeemable dollar-backed token after about 18 January 2027 (payment stablecoin
   law). The money layer becomes dollars through the processor, or a non-redeemable, non-transferable credit.
   On-ramp and cash-out stay off.
6. **Open fork (Q16).** Do investor members invest in the cooperative as a whole, in individual projects, or
   both? Under the statute an investor member is a member of the cooperative; investing in one project makes
   that project its own issuer (a subsidiary or its own cooperative with its own offering). Default until
   answered: investor membership at the cooperative level only; project-level sponsorship switched off. Q16
   blocks the design of the investor slices.

**Supersedes any rename goal.** If an earlier note or slice treats renaming investor language as a goal, D-B
supersedes it: keep investor naming for real investor shares. No wave-1 slice entry in `metadata.json` states a
rename goal. One wave-1 sentence is in tension with D-B and should be softened by its lane: `docs-truth` is told
to "strike the dividends claim" at `product-guidelines.md:47` ("Shares grant Economic Rights (Dividends)"). Under
D-B investor shares do carry capped, bylaws-governed distributions. Striking the unqualified claim is still
right (return is never fixed or guaranteed), but the line should be reworded to say distributions are capped and
set by bylaws rather than deleted outright, and must not assert a return. No other wave-1 slice conflicts.

**Reference briefings** (research for counsel, **not legal advice**; several statute points in them are marked
unverified and must be checked by counsel before anyone relies on them):
[cooperative blueprint](https://claude.ai/artifact/LowQyHCrVXw9osXUJYhfyp) and
[legal launch path](https://claude.ai/artifact/1XJcGVW1d7tzZ3XtPd8cz1).

---

## 1. Definition of done

"Production ready and dev complete" means **all** of the following are true on `main` and on the deployed
staging services, each with recorded evidence (a commit, a CI run, a QA verdict or a log line):

| # | Area | Exit criterion (verifiable) |
|---|---|---|
| D1 | Money/value correctness | Every money path (add funds, sponsorship, sale, cash-out, task escrow, allocation/award, treasury admin, invoices) is either (a) idempotent by a stable key, durable-before-call or node-first-with-replay, with ambiguous outcomes reported as unconfirmed and a reversal path designed; or (b) refused at the server behind a named switch that defaults off. No path records money as paid without a rail receipt. ArdaNova keeps a server record of every cash-out in flight. |
| D2 | Kill switches | Sponsorship, sell-back, on-ramp and cash-out each have an individual server switch, default **off** in the base `appsettings.json`; each is reported by a capabilities read and each refusal is a typed code the client renders. |
| D3 | Data and schema | Every Prisma migration on `main` is applied to the deployed database by an automatic migrate-on-deploy step; a drift check fails CI when schema, migrations and the generated C#/Zod/DBML disagree; a backup exists and a restore has been rehearsed once into a scratch database with the time recorded. |
| D4 | Security | Authn/z: every mutating API route requires the actor assertion or the admin key, and admin-only money routes are refused unless their switch is on. Secrets: no Stripe key anywhere in ArdaNova; AZOA keys are the four scoped keys and the boot check proves all four distinct. Rate limits on, security headers on both tiers, `npm audit --omit=dev` and `dotnet list package --vulnerable` clean at high. MCP tools take no caller-supplied user id as authority. A separate security review is recorded for every money or auth slice. |
| D5 | Reliability and operations | `/health` and `/ready` on both tiers report economy mode, migration state and dependency reachability; every API request is logged with method, route, status, duration and a correlation id that the BFF propagates; unhandled errors are reported to one place; the operator alert webhook fires on outbox parking and key-fingerprint mismatch; `conductor/RUNBOOK.md` has deploy, rollback, migrate, restore and "switch money off" procedures. |
| D6 | Quality gates | On `main`: `tsc --noEmit` clean in a fresh worktree, lint clean, vitest green, `dotnet test` green, with no test that passes because it was skipped silently (the live-node E2E must report "skipped" and is a separate pre-release gate). CI gates exactly what the release check claims. Known failing tests are fixed or deleted with a reason. |
| D7 | UX completeness | Every reachable page has loading, empty and error states and no dead end, judged against `C:/Users/atooz/.gemini/UI-UX-guidance.md`. Signed-out visitors can preview a public project (uxqa S-05/F2). No page states the economy mode from a hard-coded string. |
| D8 | Accessibility basics | axe on the uxqa route set: zero serious/critical violations; keyboard-only completion of the money flows at 390 px; focus visible; every control has an accessible name. |
| D9 | AZOA integration contract | Every ArdaNova obligation in `conductor/ARDANOVA-AZOA-INTEGRATION-CONTRACT.md` is implemented or explicitly descoped in this spec (§4); the contract names ArdaNova's partner identity (sub-product, broker binding `ARDANOVA`) and the reduced tenant payout status; the AZOA drift check runs in CI; AN-1 is deployed and AN-2/AN-3 are tracked in `gated-commerce-and-azoa-settlement`. |
| D10 | End-to-end QA | A seeded QA member **with a claimed AZOA account** exists, so the "ready" payout branch and the reduced four-field status are verified on the deployed build; the signed-in uxqa pass runs after every deploy with a recorded verdict; a real-node E2E (local AZOA node, Stripe test mode) runs green as a pre-release gate. |
| D11 | Documentation | Directory `AGENTS.md` notes are true for every directory a slice touched; `conductor/RUNBOOK.md` current-state block is updated; `tracks.md` reflects real status; stale specs that describe direct Stripe or Connect are corrected. |
| D12 | Dev complete | Every track in `conductor/tracks.md` is either closed with evidence, explicitly descoped with a reason, or listed as post-launch with an owner. |

**Cooperative model (D13), gated before the real-money owner gate** (plan Phase 6). Not part of the release
candidate (D1-D12); it must be met before any real-money switch is considered:

| # | Area | Exit criterion (verifiable) |
|---|---|---|
| D13 | Cooperative model | Member classes exist on the member record and the patron floor and dual-majority rule (§ 7-58-514) are enforced in code on any mixed vote; the invest flow is re-based onto investor shares with server-stored disclosure acknowledgement, per-investor limits and eligibility, transfer lock and capped distributions, behind a switch that defaults off; a non-transferable patronage ledger exists; buy-back and success-unlocked resale are removed; counsel has answered Q16 and the exemption/intermediary question on record. |

**Not part of done:** real money (any live Stripe key on AZOA, any money switch on in production), and every
item in §6 that is owner- or counsel-gated.

---

## 2. Current state by area

### 2.1 Shipped on `main` today (verified with `git log origin/main`, do not re-plan)

| Item | Commit | Files |
|---|---|---|
| AN-1: dual-shape payout account status (full and reduced four-field) | `03f622f` (#29) | `B/ArdaNova.Infrastructure/Azoa/AzoaCashOutClient.cs` |
| Legacy Algorand signer quarantined: refuses value ops, refused in Production; `contracts/README.md` corrected | `d434d21` (#30) | `B/ArdaNova.Infrastructure/Algorand/AlgorandService.cs`, `DependencyInjection.cs`, `T/.../LegacyProviderQuarantineTests.cs` |
| Cash-out ambiguity honest ("nothing was sent" only for a real refusal); explicit refusal mapping; keyless `payouts.sellUnits` and `beginWithdrawDestinationSetup` removed; `TenantConsentProbe` no longer reads as consent revoked | `11851bc` (#32) | `B/ArdaNova.API/Controllers/MoneyRefusal.cs`, `AzoaCashOutClient.cs:232`, `C/server/api/routers/payouts.ts`, `C/lib/azoa-money/transport.ts` |
| Home economy banner reads the backend mode; AZOA contract drift check really runs in CI | `c8d5df6` (#31) | `C/components/brand/economy-banner.tsx`, `C/lib/health/economy-mode.ts`, `.github/workflows/ardanova-client-image.yml` |
| A final-looking code releases a key only on its own status family (definite only on real 4xx/409) | `9f8edcf` (#33) | `MoneyRefusal.cs:222-226` |
| AZOA "no account" (`TENANT_NOT_FOUND` prefix, null code) is setup-needed | `5f89a93` (#34) | `B/ArdaNova.Infrastructure/Azoa/AzoaNodeClient.cs`, `AzoaCustodialAccountController.cs` |
| Setup-needed copy for no-account members via a wrapper around the SDK gate | `c7b01d2` (#35) | `C/lib/azoa-money/money-gate.tsx` |

CI (`ArdaNova release artifacts`) is green on `c7b01d2` (run 46436849889).

### 2.2 In progress elsewhere (do not plan over)

- **ops-migrations** (another agent, now): applying the missing `20261115000000_commercial_primitives_and_receipts`
  migration to the live database (five endpoints answered 500 without it) and adding a migrate-on-deploy
  step. Assumed to touch `ardanova-client/prisma/migrations/**`, `railway.toml`, Dockerfiles,
  `.github/workflows/**`, and possibly `ardanova-client/package.json` scripts and `B/ArdaNova.API/Program.cs`.
  This track treats those paths as **locked until ops-migrations merges** (plan Phase 2 depends on it).
- **gated-commerce-and-azoa-settlement** (another agent is editing the track): owns AN-2 (first-party payout
  setup hand-off) and AN-3 (goods decision) per AZOA spec §21; this track does not edit it.

### 2.3 Live facts (read 2026-11-30)

`ardanova-bff`: `ASPNETCORE_ENVIRONMENT=Staging`, `Azoa__Mode=Simulated`, `Algorand__Provider=Azoa`,
`Azoa__EnableFundingCheckout=true`, `Azoa__OnRamp__Enabled=true`, `Azoa__EnableCustodialAccounts=true`,
`Azoa__EnableSettlementOutboxWorker=true`. AZOA holds only a Stripe **test** key. Backend logs carry SQL but
no request lines. No QA member has a claimed AZOA account, so the "ready" payout branch and the reduced
four-field status are unverified live.

### 2.4 State by area (done / missing)

| Area | Done | Missing (gap IDs in §3) |
|---|---|---|
| Money correctness | Sponsorship and sale are durable-before-call (`FundingIntentService.cs:270-276`, `PayoutService.SaleAdmission.cs:98-141`); outbox lease/reconcile (`EconomicOutboxDispatchService.cs`); request-key doctrine in the client (`C/lib/commerce/persisted-request-key.ts`) | G-01 cash-out record, G-02 reversal channel, G-05/G-06/G-07 records without a rail, G-08 hold orphans, G-09 mirror credit, G-10 key rotation, G-11 release mandate |
| Switches | `Azoa:EnableFundingCheckout`, `Azoa:OnRamp:Enabled` exist | G-03 sell-back and cash-out switches; base defaults on (`appsettings.json`, RUNBOOK owner decision) |
| Securities controls | Node KYC fail-closed; per-project sponsor cap; founder sale refused | G-04 disclosure ack is UI-only; authorization policy has no caller; G-22 raise expiry |
| Schema | Migrations exist; generated contract asserted in CI | G-15 live DB missed a migration (ops-migrations), backups unrehearsed |
| Security | Actor assertion HMAC + replay ledger; actor rate limiting (`Program.cs:86,145`); client HSTS/frame headers (`C/middleware.ts:12-43`); scoped keys | G-13 four-key check, G-14 MCP tools, G-20 handoff key |
| Ops | `/health`, `/ready` (`Program.cs:155-164`); operator alert webhook | G-16 request logging/correlation, error reporting |
| Quality gates | release:check runs lint/typecheck/test/build (`scripts/frontend-release-check.mjs:20-30`) | G-17 auth config tests, Prisma types in fresh worktree, hollow/trivial tests |
| UX | Money pages honest after today's fixes | G-12 SimulationNotice, `getArdaBalance` 400, G-23 states sweep, S-05 public preview |
| Contract | A1-A3, A7-A15 implemented | A4 route drift, A5 no trigger, A16 mandate, A17 dormant, partner identity clause |
| QA | uxqa harness, 12 personas | G-18 ready member, G-19 real-node E2E |

---

## 3. Consolidated gap list

De-duplicated across the four inventories and today's QA. Risk: H/M/L. "Slice" names the partition slice in
`metadata.json` that closes it; "done" means shipped today; "descoped" is explained in §5.

| Gap | Risk | What | Evidence | Sources | Slice |
|---|---|---|---|---|---|
| G-01 | H | ArdaNova keeps no record of a cash-out in flight; the browser's saved key is the only memory, so a cleared browser plus a new key can pay out twice | `B/.../Services/Implementations/AGENTS.md:98-110` ("node-owned cash-out that ArdaNova READS BACK"); `PayoutService.cs:640-740` | BE-H2 (remainder), ledger P5-30, live QA | `cashout-durable-record` |
| G-02 | H | No path for a card refund, chargeback or bank-payout reversal into ArdaNova state; no `REVERSED` status | `FundingIntentStatus.cs`, `PayoutStatus.cs`; contract `:178-179` (P3-13 drills unrun) | CR-3, CR-5, CR-9 | `money-schema` + `reversal-channel` (built, switched off) |
| G-03 | H | Sell-back and cash-out have no switch of their own; `OnRamp:Enabled` and `ClaimInvites:Enabled` default **true** in the base file | `appsettings.json:9-43`; `RUNBOOK.md` "Owner decision" | SE separation option 1, BE §2a | `money-kill-switches` |
| G-04 | H | Disclosure acknowledgement is UI-only; version is a client constant; server checks only non-empty; `FinancialAuthorizationPolicy.TryValidateFundingAuthorization` has no production caller | `C/lib/commerce/sponsorship-request.ts:17`; `FundingIntentService.cs:184`; `FinancialAuthorizationPolicy.cs:131-204` | SE controls | `money-kill-switches` (policy), `money-schema` + `disclosure-acks-server` (acks) |
| G-05 | M | Admin `funding-inflow` adds a caller-supplied USD figure with no key or evidence; `apply-index-return` books an 8% return ledger-only | `TreasuryController.cs:53-68`; `TreasuryService.cs:246-399` | BE-M4, SE index fund | `admin-ledger-guards` |
| G-06 | M | `trust-protection` marks `protectionPaidOut=true` and creates PENDING payouts with no rail; treasury debit is a log line | `ProjectTokenService.cs:1724-1795` | BE-M5, SE trust protection | `admin-ledger-guards` |
| G-07 | M | Issuer marks own invoice Paid; caller-supplied `feeMinorUnits` and free `currencyCode` forwarded | `CommercialDocumentsService.cs:400-424`; `C/server/api/routers/money.ts:325-410` | BE-M6 (DEF-ARDA-08), CB-M2 | `admin-ledger-guards` |
| G-08 | M | Hold opened on the node before the local `TokenAllocation` row; no orphan sweeper | `ProjectTokenService.cs:1091-1135` | BE-M9 | `hold-and-mirror-integrity` |
| G-09 | M | Local `TokenBalance` mirror credited without node backing; no wrapping transaction | `ProjectTokenService.cs:972-1004,1360-1395`; `PayoutService.cs:872-877` | CR-6 | `hold-and-mirror-integrity` |
| G-10 | H | Value-key rotation during an open settlement can double-settle; the fingerprint check only logs | `AzoaExchangeProof.cs:65-120`; contract `:543-553` (P6-03, P3-16) | BE-H3, BE-L1, BE-L2 | `key-rotation-guard` |
| G-10a | H | Key rotation is unsafe with ANY open settlement until settlements record the key they were sent with; interim procedure in `conductor/RUNBOOK.md` "Rotating the AZOA value key" | AZOA `ExchangeHoldSourceIdentity.cs:10-11` | PR #55 review | money-schema PR, then `key-rotation-guard` rework |
| G-11 | M (dated) | Release mandate for matured worker windows not built; build by **2026-12-23**, first window matures 2027-01-23 | contract `:702` (P4-04) | BE-M8, contract A16 | `release-mandate-client` |
| G-12 | M | `/news`, `/notes`, `/patterns` hard-code "ECONOMY: SIMULATED"; `tokenBalances.getArdaBalance` answers 400 for a no-account member; dormant AZOA SDK client defaults to the API's own port | `C/components/brand/simulation-notice.tsx:19-23`; `C/server/api/routers/token-balances.ts:66-67`; `C/lib/azoa-sdk/client.ts:53-54` | live QA, CB-M4, CB-L1, CB-L5 | `member-surface-honesty` |
| G-13 | M | Four-key separation: `AreCredentialsSeparated` compares three keys; issuance key checked elsewhere | `B/ArdaNova.Infrastructure/Azoa/AzoaSettings.cs`; `Azoa/AGENTS.md:34-39` | CR-10, BE-L4 | `money-kill-switches` |
| G-14 | L | MCP mutating tools take caller-supplied user ids; `referral_complete` has no authorisation; AI client registry lists tools that do not exist | `B/ArdaNova.MCP/Tools/GamificationExtendedTools.cs:89-96`; `ardanova-ai-client/AGENTS.md:17-24` | BE-L6 | `mcp-tool-authority` |
| G-15 | H | Live DB missed a migration; no migrate-on-deploy; backups and restore never rehearsed | five endpoints 500 today | live QA, uxqa S-04 history | **ops-migrations** (external) + `ops-restore-drill` |
| G-16 | M | No request lines in backend logs; no correlation id across BFF -> API; no central error reporting | live logs; `Program.cs` has no request logging | live facts | `observability` |
| G-17 | M | Two tests in `C/server/auth/config.test.ts` fail locally on `main` while CI is green (environment-dependent); client typecheck shows `Prisma` errors in a fresh worktree until generate runs; live-node E2E passes trivially when gated off and still calls `/api/user/register` and `Mint`; `MoneyRefusalCodeTests` destination-setup test was hollow | `T/ArdaNova.Application.Tests/E2E/AzoaGoldenPathE2ETests.cs:38-41`; `T/ArdaNova.API.Tests/Controllers/MoneyRefusalCodeTests.cs` | live facts, BE-L5, CR-8 | `quality-gate-truth` (tests), `ci-gates` (Prisma generate, skip reporting) |
| G-18 | H | No QA member with a claimed AZOA account: the ready payout branch and reduced four-field status are unverified live | signed-in QA today | live facts, uxqa persona notes | `uxqa-ready-member` |
| G-19 | M | No real-node E2E in any gate | `AzoaGoldenPathE2ETests` gated by `AZOA_E2E=1` | CR-8, BE-L5 | `real-node-e2e-gate` |
| G-20 | M | Handoff idempotency key constant per user (declined/expired handoff may never restart); `Delivery == "operator_stub"` refuses real email | `AzoaCustodialAccountGateway.cs:207,225` | BE-H1 (remainder), RUNBOOK PR #24 items | `handoff-restartable` (coordinate with gated-commerce AN-2) |
| G-21 | M | `PayoutService.RequestPayoutAsync` has no production caller | `PayoutService.cs:304`; `IPayoutService.cs:8` | live facts | `cashout-durable-record` (delete) |
| G-22 | M | No refund/expiry path for a raise that never completes | `ProjectGateService.cs:225-228` | SE absent controls | `reversal-channel` (designed, gated) |
| G-23 | M | Pages lack consistent loading/empty/error states; no public project preview; `shouldRetryQuery` unwired (~10 s 404 stall) | uxqa S-05/F2; `design-loop4-followups_20261018` | uxqa, design tracks | `ux-states-sweep`, `public-project-preview` |
| G-24 | M | Doc drift: contract §3/§4.1 routes, no partner-identity clause, F-R5-1 reduced status; `Middleware/AGENTS.md:38-41` Stripe ingress; `09-tokenomics/spec.md:844-869` direct Connect; `product-guidelines.md:47` "Shares grant Economic Rights (Dividends)"; stale `error_report.txt` | files cited | BE-L4, CB-H1, CB-L1, BE-M2, SE copy | `docs-truth` |
| G-25 | M | Admin unbind nulls AZOA binding with no check for open settlements, holds or payouts | `AdminAzoaBindingController.cs:49-90` | BE-M11 | `admin-ledger-guards` |
| G-26 | M | No reconciliation of ArdaNova books against the node (tenant balance/holdings reads refused by AZOA) | `AzoaExchangeClient.cs:125-160`; `TreasuryService.ReconcileAsync` | BE-M7 | `admin-ledger-guards` (honest "unavailable"); full reconcile descoped (§5) |
| G-27 | M | 120-day on-ramp lock not modelled; ArdaNova's 30-day stake hold may be confused with it | `FundingIntentService.cs:49,538` | BE-M3, CB-M6, CR-4 | `member-surface-honesty` (no hard-coded period; render server dates), lock-code mapping after AZOA names the code (Phase 4) |
| G-28 | M | P0 security tracks open in `tracks.md` (user-directory-privacy, backend-authz-hardening, api-path-segment-safety) with unverified status | `conductor/tracks.md` | dev-complete | `security-track-closeout` |
| G-29 | M | Mixed amount representations (floats in treasury, swap preview, legacy payout) | `prisma/schema.prisma:2621-2640,2665` | CB-M5 | partly `admin-ledger-guards` (float paths switched off); fixed-scale migration descoped to `financial-engine-domain-hardening` |

Inventory items **closed today** (no slice): CB-H2, CB-M1, BE-H2 (wording), BE-M1, BE-M10 (quarantine), CR-1
(README), CR-2, CR-7.

---

## 4. AZOA integration contract obligations (ArdaNova side)

| Obligation | Status | Closed by |
|---|---|---|
| A1-A3, A7, A8, A11-A15 | implemented | — |
| A4 provisioning route drift (`PUT /api/tenant/custodial-accounts/{id}` vs contract text) | contract text stale | `docs-truth` |
| A5 allocation trigger (no production caller) | **descoped** (§5) | — |
| A6 adapter stubs; legacy signer | quarantined today | deletion: `legacy-signer-removal` (owner-gated) |
| A9 typed NOT_FOUND opt-in on hold/fiat reads | partial | `key-rotation-guard` |
| A10 never rotate value key with an open settlement | log only | `key-rotation-guard` |
| A16 release mandate | absent, dated | `release-mandate-client` |
| A17 action authoring dormant | **descoped** (§5) | — |
| Partner identity (sub-product, broker binding `ARDANOVA`), F-R5-1 reduced status (AZOA §21.3 item 3) | absent from contract | `docs-truth` (ArdaNova copy, then byte-copy to AZOA by orchestrator) |
| AN-1 | **done** `03f622f`; live verification of the reduced branch in `uxqa-ready-member` | — |
| AN-2, AN-3 | owned by `gated-commerce-and-azoa-settlement` | — |
| GC5: no securities-like/token/share/ICO-like/crowdfunding sale charged through the shared Escherbridge Stripe account without counsel approval on record | enforced by keeping the economy simulated, AZOA on a test key, and money switches off; `counsel_approval_required` already mapped (`MoneyRefusal.cs:21`) | `money-kill-switches` (switches), Phase 6 gate |
| §21.4 keep-in-step | each AZOA phase's ArdaNova flows re-run by this track's QA step | plan QA step |

---

## 5. Descoped (and why)

| Item | Why | Revisit when |
|---|---|---|
| CB-H1 / BE-M2: model the AZOA sub-product/broker identity in ArdaNova code | AZOA derives the brand and binding from the API key; ArdaNova sends nothing per call. Only the contract clause is needed (`docs-truth`). | AZOA requires a partner field on a request |
| CB-H3: seller/recipient fiat payee path | Belongs to AN-2/AN-3 in `gated-commerce-and-azoa-settlement`; payees are AZOA-created; goods decision is the owner's | AZOA Phase 0b / 5 |
| CB-M3: brand stamping (`eb_*`) | ArdaNova creates no Stripe object and receives no Stripe event | never, unless own-keys |
| CB-L2: operator words hidden from sponsors | intended behaviour | — |
| CB-L3: `stripePayoutId` column | retired column; drop in a later schema cleanup with the equity-schema decision | owner answers Q8 |
| CB-L4: untested treasury/allocation procedures | those procedures are switched off by `admin-ledger-guards`; tests come with whichever is re-enabled | a switch is turned on |
| BE-M7 / G-26: full books-vs-node reconciliation | AZOA refuses tenant balance/holdings reads; ArdaNova can only report "unavailable" honestly | AZOA exposes a tenant reconciliation read |
| BE-L3 / A17: action-authoring idempotency, dormant services | no caller; belongs to `azoa-action-authoring` | that track resumes |
| A5: allocation production trigger | belongs to `treasury-reward-to-azoa-allocation`; value-moving and gated on the real-value decision | owner go-live |
| CR-10 (part): issuance route replay ledger | AZOA-side | AZOA |
| CR wallet "MX"/ARC-60 proof prefix | depends on owner Q on member self-custody wallets | owner answers Q10 |
| G-29 fixed-scale amounts | owned by `financial-engine-domain-hardening`; float paths are switched off here | that track |
| Real money, live Stripe key, any money switch on in production, Stripe objects, AZOA changes | out of scope by instruction | Phase 6 owner gate |

---

## 6. Owner and counsel questions (none blocks wave-1 engineering; Q16 blocks the investor slices)

| # | Question | Who | Safe default applied now | Engineering built regardless |
|---|---|---|---|---|
| Q1 | Is a project unit a security / investment contract? (D-B: an investor share is treated as a security; counsel confirms the exemption, and whether any contributor unit is one) | counsel | Economy stays `Simulated`; sponsorship switch off in base config; no live Stripe key on AZOA; GC5 holds | switches, server disclosure acks, authorization policy wired |
| Q2 | Is ARDA stored value / virtual currency (money transmission, Stripe restricted list)? D-A note: a redeemable dollar-backed ARDA cannot continue after about 18 Jan 2027; target is dollars through the processor or a non-redeemable, non-transferable credit | counsel | on-ramp and cash-out switches off in base config | switches, cash-out record |
| Q3 | The 50% failure "trust protection" payout does not carry over (D-A/D-B); removal is the intended end state. Counsel to confirm | counsel (confirmation) | refused unless `Treasury:EnableTrustProtection` (default off); never marked paid without a receipt; removed by `retire-unit-market` | the guard |
| Q4 | The 8% pooled "index fund return" does not carry over (D-A/D-B); removal is the intended end state. Counsel to confirm | counsel (confirmation) | `apply-index-return` refused (default off); copy does not state a return; removed by `retire-unit-market` | the guard |
| Q5 | KYB for issuers before raising? | counsel | sponsorship off; KYB stays "before first cash-out" as today | authorization policy hook can carry a KYB rule |
| Q6 | Jurisdictions, per-investor limits, accreditation (feeds the investor-share eligibility rules)? | counsel | none enabled; sponsorship off | `FinancialAuthorizationPolicy` wired so rules land in one place |
| Q7 | Who absorbs a chargeback after the ARDA was spent on a sponsorship? | owner | reversal channel designed and built behind a switch, off | `reversal-channel` |
| Q8 | Delete the unused equity/share schema? (D-B: the investor share may reuse it; decide when `investor-share-rebase` is partitioned) | owner | keep | ready-to-run deletion is not planned until answered |
| Q9 | Does ArdaNova move to its own Stripe account (own-keys)? | owner | broker mode, test key only | nothing ArdaNova-side until AZOA own-keys ships |
| Q10 | Role of member self-custody wallets? | owner | wallet connect stays as is; no ARC-60 change | — |
| Q11 | Delete the legacy signer and empty `contracts/` folders? | owner | keep quarantined | `legacy-signer-removal` ready to run |
| Q12 | Refund/expiry terms for a raise that never completes | owner + counsel | design only, switch off | `reversal-channel` design + gated implementation |
| Q13 | Is the 120-day lock node-only, or also enforced in ArdaNova? | owner | node-only; ArdaNova renders server dates, never a hard-coded period | lock-code mapping once AZOA names the code |
| Q14 | Strike "Shares grant Economic Rights (Dividends)" from `product-guidelines.md`? | owner + counsel | struck by `docs-truth` (reversal: one line) | — |
| Q15 | Error-reporting vendor (Sentry vs log-only) | owner | structured logs + operator alert webhook, no new vendor | `observability` keeps the reporter behind an interface |
| Q16 | **Blocks investor-slice design.** Do investor members invest in the cooperative as a whole, in individual projects, or both? Under the statute an investor member is a member of the cooperative; investing in one project means that project is its own issuer (a subsidiary or its own cooperative with its own offering) | owner + counsel | investor membership at the cooperative level only; project-level sponsorship switched off | nothing investor-facing until answered; `member-classes-and-patron-floor` and `investor-share-rebase` are blocked on this |
| Q17 | Can a person who only contributes money be a patron (§ 7-58-102)? | counsel | no patronage record for money-only contributors | `patronage-ledger` design |
| Q18 | Limit on investors' share of profit (§§ 7-58-1004, 1007) | counsel | distributions off; cap configurable by bylaws | capped-distribution hook in `investor-share-rebase` |
| Q19 | Does the § 7-56-509 exemption reach an Article 58 association (§ 7-58-1009)? | counsel | assume it covers patrons only | none |
| Q20 | Which offering exemption and which registered intermediary (Reg CF portal or broker-dealer, Rule 506(c), Colorado intrastate, Reg A later)? | counsel + owner | nothing offered | eligibility and limits live in one policy so the exemption lands in one place |
| Q21 | Employment status of worker-members (employee, contractor, member-worker) | counsel | contributor pay stays dollars, off | `patronage-ledger` design |
| Q22 | Can votes or membership be recorded on-chain? | counsel | no; records stay in the database | none |
| Q23 | Is the cooperative, by handling member payments, a money transmitter in Colorado? | counsel | money switches stay off | none |
| Q24 | Formation cost and time for the Colorado limited cooperative association | owner + counsel | formation not started by this track | none |

---

## 7. Assumptions (default, reversal cost)

| # | Assumption | Default taken | Reversal cost |
|---|---|---|---|
| AS1 | ops-migrations lands migrate-on-deploy and touches the paths in §2.2 | Phase 2 slices that touch those paths wait for it | low: if it does not land, `ci-gates` absorbs the step (+1 day) |
| AS2 | Changing base `appsettings.json` defaults to off does not change staging, which sets each switch explicitly in Railway | defaults off | trivial: one line per switch; staging unaffected |
| AS3 | A claimed AZOA account for a QA member can be produced through the existing handoff flow on the test node by an operator (first-party claim on AZOA) | `uxqa-ready-member` writes the procedure and a check; a human performs the claim | medium: if AZOA refuses, the ready branch stays unverified and blocks D10; escalate to AZOA owner |
| AS4 | The AZOA release-mandate route (`api/hold-release-mandates`) exists or will by 2026-12-16 | build the client against the contract behind a switch | medium: if absent, ship the client dark and record the date miss as an owner risk |
| AS5 | CI is the source of truth for "green on main"; the local `config.test.ts` failures are environment-dependent | fix the test to be hermetic | low |
| AS6 | Schema changes from several slices are serialised through one `money-schema` slice with one migration | one migration | medium: a later need adds a second migration |
| AS7 | Railway backups are available on the plan in use | `ops-restore-drill` verifies; if not, it records the gap as an owner item | low |
| AS8 | `C/middleware.ts` security headers are sufficient as a baseline; nonce CSP remains in `backend-loop4-residuals` | baseline accepted | low |
| AS9 | `gated-commerce-and-azoa-settlement` will not claim the handoff key fix; if it does, `handoff-restartable` is dropped | slice kept, coordinate before launch | trivial |
| AS10 | Day estimates assume one sonnet lane per slice and same-day review for held slices | estimates in plan | schedule only |

---

## 8. Out of scope

Building the cooperative model slices (plan Phase 5b; they are planned, blocked on Q16 and counsel); forming the cooperative; going live with real money; turning any money switch on in any environment; changing AZOA; creating Stripe
objects; deleting the legacy signer or `contracts/` folders before the owner answers Q11; deleting equity
schema before Q8; Nova AI rollout (own tracks); content/marketing pages beyond honest economy copy; the
workspace `C:/Users/atooz/Programming/ArdaNova` edits listed in AZOA §21.3 items 4-13.
