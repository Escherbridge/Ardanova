---
type: runbook
---

# ArdaNova Runbook

## Update 2026-12-02 evening - read this first

Supersedes the "Outstanding" list in the Handoff section below where they disagree.

### State

- AZOA node `azoa-api` runs Live on Algorand **testnet**: `Blockchain__Mode=Live`, `Blockchain__DefaultNetwork=Testnet`,
  `CustodialAccounts__CustodyMode=Platform`. "Staging" is not a custody mode; valid values are Disabled, DevelopmentOnly,
  Platform/Node, KmsHsm. Mainnet boot guard: AZOA #52 (`17df5ef`). Link over an unused child account: AZOA #53 (`cf2ebc5`).
- Node return origin for the ArdaNova client: `Tenant__ClaimInvites__AllowedReturnOrigins__1=https://ardanova-client-production.up.railway.app`.
- ArdaNova treats live testnet/devnet as practice (#111); BFF `/health` reports `economy: testnet`, `mismatch: false`.
- Platform key `AZOA__Algorand__PlatformMnemonic` is set on `azoa-api` (never printed). Reserve address
  `SY6ZI4LSZAOSQUVFV77T3ROL6L5YFLLOGCGDH5VJF6SDNV3MXPC4AH3JHI` (`Reserve__ExpectedAddresses__Algorand`) is **unfunded**.
- Images: private Railway bucket `ardanova-media`; BFF `STORAGE_PROVIDER=S3` with `${{ardanova-media.*}}` references.
  Reads via `/api/media/{key}` (302 to a signed GET, public folders projects|posts|avatars). Upload + read verified live.

### Shipped 2026-12-02

Wide home feed #105; project page #106; tag feed #109; shared FeedItemCard and FeedFilterToolbar #119; skills taxonomy
#110/#113 (26 categories, 129 specialties, 910 skills, custom skills, one picker); media #107 and uploads in posts,
avatars and project edit with server-chosen folders #118; geospatial #108/#115 (places, work mode, near search,
MapLibre + OpenFreeMap, Nominatim server-side); money copy #116; flow fixes #117 (credential on accept, draft-role
banner, treasury admin-only, event validation); handoff fault mapping #121; verification card #123/#124 (unlinked
member sees Not started and "I already have an AZOA account"); pilot demo seed with places, skills and verified
members #125/#126 (27 map pins, 20 cities).

### UX study pass 02 (draft PR #112)

Phase A: CHANGES_REQUESTED (gold 4/7); fixes shipped in #116-#119. Adapter: #114 (G1-G7), #120, #122 (claim mode).
Phase B part 1: six qa personas attested and linked (4 claim, 2 existing account). Money tasks wait on the reserve
and ARDA genesis.

### Owner next steps, in order

1. Fund the reserve with about 10 testnet ALGO (testnet dispenser; CAPTCHA).
2. Approve ARDA testnet genesis (irreversible: unit ARDA, 2 decimals, 2,000,000,000 base units):
   `POST /api/admin/platform-token/genesis {"expectedNetwork":"Testnet","confirmIrreversible":true}` with the node
   operator login (`NodeOperator__Username` / `NodeOperator__Password` on `azoa-api`).
3. Link the owner's AZOA account: `/settings/verification`, "I already have an AZOA account".
4. Decide on the local dump `C:/tmp/ardanova-20261202T185859Z.dump` (personal data).
   Then rerun pass 02 Phase B money tasks (add-funds pricing, buy, sell-back, cash-out and payout, escrow) with chain
   checks (`uxqa/checks/chain.mjs`, https://testnet-idx.algonode.cloud), then a Phase A re-run for feeds and mobile.

### Known issues

- GitHub is not creating `pull_request` CI runs. Dispatch `gh workflow run ardanova-client-image.yml --ref <branch>`
  and merge only when Validate .NET API and Validate Next.js client pass. #117 merged without CI (local checks only).
- AZOA repo: the .NET integration step hangs to 1h on main; gitleaks, frontend audit and E2E fail on main (unexamined).
- Verification card still shows the vendor session expiry line and "Open verification" while the vendor is unavailable.
- Deferred: record-based `/api/media` visibility; credential grant not atomic with accept; people-by-area search;
  guild and event maps; home and tag feeds on FeedItemCard; admin skill merge UI; escrow UI copy sweep; demo images.

## Handoff 2026-12-02 - read this first

Written for a fresh session taking over ArdaNova. Where an older section below disagrees, this one wins.

### State

- `main` = `ae50704` (#103), live on Railway: `Ardanova-Client` and `Ardanova-BFF` both SUCCESS; `GET /health` on the
  BFF reports `healthy`, `economy: simulated`. Database: 36 migrations applied, last
  `20261206000000_azoa_status_checked_at`. No open pull requests other than the one that added this section.
- Merged 2026-12-01/02: #99 (event create crash outside UTC), #100 (empty-Tasks link, delete flows, feed drops cards of
  deleted objects, `Directory:HiddenAccountIdPrefixes`), #101 (schema: `User.azoaStatusCheckedAt`), #102 (AZOA is the
  source of truth for verification), #103 ("Verify with AZOA" card, link return, `/admin/kyc` labelled Historical).
- AZOA node (separate repo, JadeZaher/azoa-autonomous-zones-of-action) is live at `45f1e665`: open registration, test
  banner, operator attestation, two-phase member link, eight workflow templates. Canonical origin
  `https://azoa.ardanova.com`. Citizen-developer work (open authoring, developer access, devkit) is in flight in
  another session; it does not touch this repo.

### Decisions in force (owner, 2026-12-01/02)

- "Full engineering ready" = the pilot demo QA battery passes. Identomat is the identity provider; Algorand testnet for
  full fractionalization flows later; sell-back and cash-out stay on; no database backups/PITR for now.
- Feed: everything is a post. UI reference: ElevateImpact (a quality reference; keep ArdaNova's identity).
- Account model (2026-12-02): "the model should be the platform is a kyb account and customers work within the ardanova
  flows". ArdaNova is the KYB tenant on the AZOA node; members are custodial accounts under it and verify inside
  ArdaNova. No default "secure link" or AZOA page for members; their own AZOA account stays optional and secondary.
- AZOA accounts are the only source of KYC/KYB. ArdaNova stores the link (`azoaAvatarId`) and a display cache only.
- Tests run upstream: no full suites, broad builds or Playwright on the owner's machine. GitHub CI and the Railway
  build decide. Browser checks only against a live release, sparingly. A local run, if unavoidable: one filtered
  project, `dotnet test -m:1`, `vitest run <file>`, foreground, nothing left running. Never touch `hexweave.exe`,
  `python ... queue.py` or `core_owner` processes.
- Lanes: sonnet by default, haiku for lookups, opus rarely, never fable; one independent review only where risk
  warrants; merge on green CI; verify the deploy.

### How verification works now (#102, #103)

- Every value gate calls `AzoaValueEligibilityService.RequireReadyAsync`, which reads the node live and fails closed.
- A test verdict is refused outside practice: `if (status.IsTestVerification && !await practice.Value)` returns
  `TEST_VERIFICATION`. Practice (`EconomyStateVerificationPosture.IsPractice`) needs the node readable, its
  `blockchainMode == "simulated"`, not proven live, and `Azoa:Mode` not `Live`. `Disabled` is not practice.
- Linking an existing AZOA account: `AzoaAccountLinkService` always confirms for the signed-in member
  (`node.ConfirmMemberLinkAsync(user.id, code, ct)`); the client never sends a member id. Client contract:
  `ardanova-backend-api-mcp/api-server/src/ArdaNova.API/Controllers/AGENTS.md` section "Connect an existing AZOA
  account (client contract)".
- Client: `src/lib/azoa-money/link-return.tsx` strips `link_code` from the address bar before anything else and posts
  it once; `withoutLinkCode` in `auth-navigation.ts` removes it from every sign-in callback (also `middleware.ts`).
  Plain "Verified" only when the source is exactly `vendor` (`verification-status.ts`); anything else is "Test
  verification".
- Live settings: BFF `Azoa__Mode=Simulated`, `Directory__HiddenAccountIdPrefixes=qa-`. Node:
  `Registration__Enabled=true`, `Kyc__OperatorAttestation__Enabled=true`. The owner's AZOA account is KYC-attested
  (expires 2027-01-01) and the ArdaNova tenant is KYB-attested; both are test-posture verdicts.

### Outstanding, in order

1. **Browser check of what shipped (live only).** Not yet seen in a browser: the verification card on
   `/settings/verification`, the link return on `/portfolio/withdraw`, the empty-Tasks "New Item" link,
   `/events/create` in a non-UTC zone, the three delete dialogs, `/people` hiding `qa-` accounts. Most need a signed-in
   member (Google sign-in is the owner's).
2. **Owner links their AZOA account** to their ArdaNova member through "I already have an AZOA account". Until then
   the owner's attested verdict does not reach ArdaNova.
3. **Node custody mode.** `CustodialAccounts:CustodyMode` on the node is `Disabled`, so wallets never become ready.
   Set it for Staging on `azoa-api`, then walk the pilot money path in practice mode: account setup, add-funds
   pricing, sell-back and cash-out. Cash-out also needs a fiat payout account and an off-ramp.
4. **Pilot demo data.** The 30-project scenario via the seed commands; mark demo members verified through the seed,
   not by hand; clean up QA-created guilds; leave the seven real-looking accounts alone.
5. **Gaps from #103.** Both entry buttons start the same handoff (the contract has no new-versus-existing
   parameter). Nobody checked whether the backend still accepts a legacy KYC submit; if it does, freeze it behind an
   off-by-default flag (design row A5). `/admin/kyc` still has its unbind tool.
6. **Admin read-only panel** per member (linked AZOA id, source, verifiedAt, checkedAt): designed, not built.
7. **Backlog:** release-mandate prerequisites; legacy sale path race; balance reconciliation; worktree and scratch
   cleanup from explicit lists (about 90 `ardanova-*` worktrees under `C:/Users/atooz/Programming/_content-wt/`;
   branches are kept, never deleted); before real value: close registration or add CAPTCHA, MFA, real outbound email.
8. **Owner-side prerequisites for the testnet switch:** Identomat credentials and callback, funded testnet reserve,
   vesting windows, ARDA re-created on testnet.

### Assumptions the owner has not confirmed (default; cost to reverse)

- An attested verdict never survives into a real-value posture (code-level; low).
- One AZOA account links to at most one ArdaNova member (unique indexes on both sides; medium).
- Accounts that originated with another tenant are refused for linking (low).
- The KYB subject for the pilot is the ArdaNova tenant itself; fund-raising projects as their own business accounts
  come later (medium).
- Legacy `KycDocument` rows are frozen, not deleted; purge is the owner's call.
- Local database dumps (personal data) stay on the owner's machine until the owner says to delete them.

### Operating notes

- Railway CLI is linked in `C:/tmp/rw-azoa` (services `Ardanova-Client`, `Ardanova-BFF`, `ardanova-postgress`,
  `azoa-api`, `azoa-frontend`). Deploy check: `railway deployment list --service <name> --json`.
- Secrets by reference only: `railway run --service <svc> -- python <script>`; never print, log or write a value;
  never open `.env*`. Database scripts must run under `Ardanova-Client` (it has the public `DATABASE_URL`).
  On Windows pass a script file, not a multi-line `python -c`.
- Migrations are expand-then-use: a schema-only pull request first (commit the generated entity and `Ignore` the
  property in `ArdaNovaDbContext`), verify live after a dump, then the code pull request that maps it and moves
  `RequiredMigrationReadiness`.
- Shared-repository hazards: never `git stash` (shared across worktrees), never `git add -A`, never link
  `node_modules` between worktrees. After a squash merge, a branch stacked on the merged one must be rebased with
  `git rebase --onto origin/main <old-base>`.
- CI formats changed client files with Prettier (80 columns); a one-line edit made without the formatter can fail the
  client check.
- Stripe: test mode only; create or change nothing on a live account; no webhook endpoints created or deleted.
  Do not enable `LAUNCHER_ENABLED` or `MEMBERSHIPS_ENABLED`. Do not touch `pilot-*` rows except through the seed
  commands, and do not delete the owner's "eeee..." event. QA adapter use is limited to `qa-*` rows.
- Design documents from the previous session (local, outside the repo), under
  `C:/Users/atooz/AppData/Local/Temp/claude/5128fce53971ecb8/fb39fdaf-7844-431a-b09d-53728b944231/scratchpad/`:
  `ardanova-pilot/azoa-source-of-truth-design.md`, `ardanova-ui/unified-feed-plan.md`,
  `ardanova-ui/elevate-inspiration.md`, lane briefs `ardanova-wave1-brief.md`, `ardanova-ui/ui-lane-brief.md`,
  `ardanova-ui/feed-lane-brief.md`, and helper scripts in `coord-db/`.

### Review record

- #102: independent review and scan, eight findings fixed before merge. #103: security review, two medium findings
  fixed before merge (link code in the sign-in redirect; test verdict shown as Verified).

## Schema migrations on deploy (2026-11-30)

- **Procedure:** the client image's entrypoint (`ardanova-client/scripts/start-with-migrations.sh`) runs
  `prisma migrate deploy` before `node server.js`; a failed migration exits the container before it listens.
  `GET /api/health` reports `schema: ready | pending | unknown`. Details and the backup step:
  `ardanova-client/prisma/migrations/README.md` §Deploys.
- **Incident 2026-11-30:** deploys had never run migrations, so the released DB lacked
  `20261101000000_sale_admission_proof` and `20261115000000_commercial_primitives_and_receipts`; the backend threw
  `42P01`/`42703` (e.g. `GET /api/Payouts/me`). Applied manually after a `pg_dump`; row counts unchanged, Prisma diff empty.

## Backup and restore (rehearsed 2026-11-30)

**Gaps, read first.** (1) No scheduled backup exists. (2) No off-machine copy exists; the only backup is one local file
(below). (3) A migration that fails part-way (Prisma status P3009, the DB left half-changed) has NOT been rehearsed; only
the clean "restore, then roll forward" path has. (4) Railway-managed backups on this plan are unverified (below).
(5) The drill used a scratch PostgreSQL 17.5 server on this machine, not Railway, so Railway restore time is unknown.
(6) Owner action: add `https://ardanova.com/api/auth/callback/google` to the Google OAuth client before `AUTH_URL` can move
from the Railway host to `ardanova.com`. Until then every tRPC mutation on `ardanova.com` is refused as cross-origin, because
the POST origin check compares against `AUTH_URL` (`ardanova-client/src/app/api/trpc/[trpc]/route.ts:91-114`).
(7) The ArdaNova tenant on AZOA has not completed business verification: on-ramp price registration is refused 403
`KYB_REQUIRED` at backend boot, so add-funds cannot price a purchase.
(8) The rollback, migration-failure and money-off procedures below were written from code and CLI help, not rehearsed.

**Backup (what was run 2026-11-30, before the two late migrations).**
The live server is PostgreSQL 17 (17.11). Client tools must be 17 or newer: a v16 `pg_dump` refuses a v17 server, and a v16
`pg_restore` cannot read a v17 archive. The dump was taken with PostgreSQL 17.5 tools from outside Railway:

```sh
"C:/Program Files/PostgreSQL/17/bin/pg_dump.exe" -d "$DATABASE_URL" -Fc --no-owner -f ardanova-<UTC stamp>.dump
"C:/Program Files/PostgreSQL/17/bin/pg_restore.exe" --list ardanova-<UTC stamp>.dump   # must exit 0
```

`DATABASE_URL` is the Railway public connection URL for the Postgres service; never paste it into a log or a ticket. The
result is `ardanova-20261130T144811Z.dump` (custom format, gzip, 363 KB, 108 tables, 781 TOC entries, `_prisma_migrations` at 27).
Before any migration that is not purely additive, take a fresh dump and run `--list` on it; merging to `main` applies migrations.

**Where backups may live.** The dump contains personal data (19 users at this date). Keep it only on an encrypted owner-controlled
disk, never in git, a repo, chat or a shared drive. **Retention and deletion are an owner decision, not yet made**: today's
dump is a local file under the Claude scratchpad of the engineering machine, awaiting that decision. It has not been deleted.
Proposed (not adopted) default: keep the newest dump taken before each migration for 30 days, then delete.

**Restore into a scratch database (proved; times measured on a laptop, 363 KB dump).**

1. Get a v17 server you control. No container was needed: `initdb -D <dir> -U <user> --pwfile=<file> -A scram-sha-256` then
   `pg_ctl -D <dir> -o "-p 54417 -c listen_addresses=127.0.0.1" start` with the 17.5 binaries (a `postgres:17` container on an
   unused port works the same). Never port 5432. Server up: a few seconds.
2. `pg_restore --list <dump>`: exit 0, 165 ms.
3. `createdb ardanova_restore_drill`: 0.6 s.
4. `pg_restore -h 127.0.0.1 -p 54417 -d ardanova_restore_drill --no-owner --no-privileges --exit-on-error <dump>`:
   **exit 0, 2.4 s, empty stderr.**
5. Verify: 108 base tables in `public` (the dump lists 108 `TABLE DATA` entries); per-table row counts for all 108 tables equal
   the `COPY` row counts inside the dump (User 19, Post 21, Project 1, PlatformTreasury 1, `_prisma_migrations` 27); all 27
   `_prisma_migrations` rows finished and none rolled back (last: `20261101000000_feed_help_wanted`).
6. Roll forward: with `DATABASE_URL` pointing at the restored database, from `ardanova-client`:
   `npx prisma migrate status` listed exactly `20261101000000_sale_admission_proof` and
   `20261115000000_commercial_primitives_and_receipts` as unapplied (24 s, mostly `npx` start-up);
   `npx prisma migrate deploy` applied exactly those two, exit 0 (38 s, same overhead);
   `npx prisma migrate status` then said "29 migrations found ... Database schema is up to date!". After roll-forward:
   29 finished migrations, 113 tables, the four counts above unchanged.
7. Tear down: `DROP DATABASE`, `pg_ctl stop`, delete the data directory. All done; nothing left running.

**Restoring production.** Restore into a NEW database (or a new Railway Postgres service), never over the live one. Check steps
5 and 6 there, then point the backend and client `DATABASE_URL` at it and redeploy; keep the old database until the owner signs
off. The client entrypoint runs `prisma migrate deploy` on start, so a restored older backup rolls itself forward on the next
client start; run step 6 by hand first to see what it will apply. Time-to-restore for production data volume is unmeasured; scale
the 2.4 s from 363 KB with care and re-time on the first real restore.

**Railway managed backups (unverified).** `railway` CLI 5.58.0 `--help` lists `railway postgres pitr` with `status`, `enable`,
`restore --at <time>` (restores into a NEW service), `backup` (on-demand) and `schedule` (automatic schedule). That shows the
feature exists in the CLI; whether it is enabled on this project, and whether the current plan includes it, was NOT checked
(no live Railway call was made). Owner item: run `railway postgres pitr status` for the Postgres service, or open the service's
Backups tab, and record the answer here. Until then treat Railway backups as absent.

## Deploy, rollback, migrate, switch money off (written 2026-11-30 from code and CLI help; not rehearsed)

### Deploy

- A push to `main` deploys the client and the backend on Railway (a Railway-side setting, not visible in this repo). The CI
  workflow "ArdaNova release artifacts" (`.github/workflows/ardanova-client-image.yml`) runs on pushes to `main` that touch
  `ardanova-backend-api-mcp/**` or `ardanova-client/**` and publishes the API and client images, recording immutable
  `@sha256:` digests. A docs-only push does not run it.
- The client container starts with `ardanova-client/scripts/start-with-migrations.sh`: `prisma migrate deploy`, then `node server.js`.
  A failing migration exits non-zero before the server listens. The Railway service healthchecks `/api/health` (path set
  2026-11-30, timeout 180 s), so a deployment that cannot migrate never becomes healthy and the previous one keeps serving.
- Watch after a deploy: client `GET /api/health` must show `commit` equal to the pushed SHA and `schema: ready` (`pending` = a
  shipped migration is unapplied, `unknown` = the check failed; the endpoint answers 200 either way). Backend `GET /health`
  shows `economy` (`live | simulated | disabled`); it is `simulated` today. Backend `GET /ready` reports dependency state.
- Never use `railway up`, source upload or mutable image tags for a release (`railway.toml`).

### Rollback

- The Railway CLI (5.58.0, checked with `--help` only) has no rollback command. It offers `railway deployment list` (IDs and
  statuses), `railway redeploy` (redeploys the latest deployment; `--from-source` pulls the latest commit or image) and
  `railway down` (removes the most recent deployment). Whether `down` puts the previous deployment back into service is
  **unverified**. The dashboard route is the service's Deployments tab: open the previous successful deployment and redeploy or
  roll back to it (**unverified**, not clicked). For a digest-pinned service, re-pointing the image reference at the previous
  `@sha256:` digest from the workflow manifest is the other route.
- **A rollback does not undo a migration.** The database stays at the new schema. That is why migrations must be additive
  (new tables, nullable or defaulted columns): the previous code then still runs on the newer schema. If the previous code
  cannot run on it (a non-additive migration slipped through), do not roll the code back blindly: either ship a fix forward,
  or restore the pre-migration backup into a NEW database (Backup and restore, above) and point both services at it, which
  loses writes made since the backup. Decide with the owner; the second is data loss.

### Migrate

- Rule: additive only. A migration that drops, renames, retypes or adds a required column needs a reviewed plan and owner
  sign-off, because merging to `main` applies it to the live database on the next client start
  (`ardanova-client/prisma/migrations/README.md` §Deploys).
- Before merging any migration: take a fresh custom-format `pg_dump` with v17 tools and run `pg_restore --list` on it (Backup
  and restore, above). Roll forward on a restored copy first when the change is not trivial.
- A failed migration looks like this: the new deployment fails its `/api/health` check and is never promoted; the old
  deployment keeps serving; Prisma records the migration as failed in `_prisma_migrations`, and every later start of the client
  refuses with `P3009` until someone resolves it. Never auto-`resolve`. **Manual outline (not rehearsed):** read the failed
  row and the container log; inspect what the migration half-applied; either restore the pre-migration backup into a new
  database, or undo the partial change by hand and run `prisma migrate resolve --rolled-back <name>`, fix the migration in
  a new PR, and redeploy. Never edit an applied migration file.

### Switch money off

Set on the **backend** service in Railway, then redeploy or restart it: the switches are read once at boot (`MoneySwitches`
singleton, `Azoa/AGENTS.md` §Money switches), so changing a variable alone changes nothing until restart. Anything but a
literal `true` reads as off. A switched-off route answers 403 `payments_not_configured` before any row is written or AZOA
call made. Names checked against `AzoaSettings.cs` and `AdminMoneySwitches.cs`.

| Variable                                             | Stops                                                                                                                                                      | Live 2026-11-30                                         |
| ---------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------- |
| `Azoa__EnableFundingCheckout`                        | new sponsorship checkout                                                                                                                                   | true                                                    |
| `Azoa__OnRamp__Enabled`                              | add funds                                                                                                                                                  | true                                                    |
| `Azoa__EnableSaleBack`                               | quote and accept of selling units back                                                                                                                     | true                                                    |
| `Azoa__EnableCashOut`                                | withdraw to a bank                                                                                                                                         | true                                                    |
| `Azoa__ClaimInvites__Enabled`                        | account handoff (moves no value)                                                                                                                           | true                                                    |
| `Azoa__ClaimInvites__Delivery`                       | declares that the node emails members a handoff: only `email` counts. Unset hides the path. A begin whose node answer is `operator_stub` is refused anyway | unset (path hidden)                                     |
| `Azoa__ClaimInvites__OperatorStubSubjectPrefixes__0` | QA only: members whose id starts with this prefix (for example `qa-`) may use the node's `operator_stub` delivery                                          | unset                                                   |
| `Azoa__EnforceFundingAuthorization`                  | when `true`, every sponsorship is refused until the platform payment asset and policy rows exist; defaults to `true` in code when unset                    | false                                                   |
| `Azoa__EnableSettlementOutboxWorker`                 | the hosted settlement loop: stops in-flight settlement (batch 1-100, interval 1-300 s when on)                                                             | not in the 2026-11-30 variable list; confirm in Railway |
| `Treasury__EnableManualLedger`                       | admin ledger entries that record money no rail moved                                                                                                       | unset (off)                                             |
| `Treasury__EnableTrustProtection`                    | trust-protection payouts with no rail behind them                                                                                                          | unset (off)                                             |
| `CommercialDocuments__AllowIssuerAttestedPay`        | an issuer marking its own invoice paid                                                                                                                     | unset (off)                                             |

`Azoa__Mode=Simulated` (the code default) keeps the economy reported as `simulated`; it is not an off switch for the rows above.

**Incident order.** (1) Stop NEW money: set the first four rows to `false` (and `Azoa__ClaimInvites__Enabled` if account
handoff is implicated), redeploy the backend, confirm `GET /api/add-funds/capabilities` reports the switches off. (2) Then
decide about the worker: the switches do not stop work already queued, which `Azoa__EnableSettlementOutboxWorker`,
`SettlementPendingPromoterService` and `ParkedPayoutReconcilerService` keep settling. Turning the worker off freezes
settlement until it is turned back on, so do it only when settlement itself is the suspected fault. (3) The three admin
variables are off unless someone set them; confirm they are unset. The `TaskEscrows` routes and the admin payout routes
`{id}/process` and `{id}/cancel` are not covered by these switches (`Azoa/AGENTS.md`).

### Rotating the AZOA value key

**Why it is dangerous.** AZOA scopes exchange idempotency to the API key (`hash(tenant, apiKeyId, requestKey)`, AZOA
`Helpers/ExchangeHoldSourceIdentity.cs:10-11`; `Managers/ReserveExchangeManager.cs:129-131`), and a receipt read answers
NOT_FOUND when the calling key is not the admitting key (`:246-254`). A settlement sent under the old key could be admitted
AGAIN under the new one. The backend now enforces this per row: every settlement records the fingerprint of the key it was
prepared under, and a row stamped under another key is **not sent and not read** until that key is back.

**Procedure.**

1. Stop new money (`Azoa__EnableFundingCheckout`, `Azoa__OnRamp__Enabled`, `Azoa__EnableSaleBack`, `Azoa__EnableCashOut` to
   `false`, redeploy; see "Switch money off"). Leave `Azoa__EnableSettlementOutboxWorker` on so open rows drain.
2. **Preferred precondition: these queries return no rows before you touch the key.** Sale-back is now guarded per row (below), so an
   open payout is held rather than lost, but draining first keeps the rotation clean.

   ```sql
   SELECT status, count(*) FROM "EconomicSettlement"
   WHERE status IN ('PENDING_DISPATCH', 'SUBMITTED', 'AWAITING_RECONCILIATION') GROUP BY status;
   SELECT status, count(*) FROM "PayoutRequest" WHERE status IN ('PENDING', 'PROCESSING') GROUP BY status;
   -- release mandates use the value key (AzoaReleaseMandateClient.cs:868-871) and AZOA's scoping of them is unverified: drain too
   SELECT state, count(*) FROM "ReleaseMandateAttempt" WHERE state IN ('PENDING', 'UNKNOWN') GROUP BY state;
   ```

   Not key-scoped, so no drain query: cash-out and fiat checkout send the CUSTODY key (`AzoaCashOutClient.cs:403-408`,
   `AzoaFiatRailGateway.cs:697-702`), not the value key. Hold commands use the value key (`AzoaHoldClient.cs:670-675`) but their
   operation id excludes it (AZOA `Helpers/HoldCommandIdentity.cs:11`, verified earlier); the NOT_FOUND handling of hold reads is
   unverified. Fiat/cash-out request keys and fungible creation keys: unverified.

3. Change `Azoa__ValueApiKey` only (there is no fingerprint to pin any more), deploy, switch money back on.

**If it was rotated with rows open.** What you see: the backend logs Critical at boot ("not the key N open settlement(s) were
stamped under"), `/ready` shows `checks.valueKey.blockedRows > 0` (`mismatched` = stamped under the old key, `unproven` = legacy
rows with no stamp), the affected rows sit in `PENDING_DISPATCH` or `AWAITING_RECONCILIATION` with
`failureCode = 'AZOA_VALUE_KEY_MISMATCH'`, and a Critical `AZOA_VALUE_KEY_BLOCKED` alert repeats hourly. Nothing was sent or
refunded. What to do: **restore the previous `Azoa__ValueApiKey` and redeploy**; the blocked rows resume by themselves within
the hour and complete under their own key; watch `blockedRows` reach 0, then rotate (steps 1-3). Never re-send, refund or
resolve a blocked row by hand. `blockedRows` counts open sale-back payouts as well as settlements.

**Rows with no stamp (`AZOA_VALUE_KEY_UNPROVEN`).** Only rows already in flight before stamping shipped. They stay blocked under
any key. Never overwrite a stamp that is already set: a row stamped under another key and blocked as MISMATCH is recovered only
by restoring the key that sent it. If, and only if, you can show which key sent an UNSTAMPED row (your own rotation history) and
that key is the one running, run this single block (it is one atomic statement: it raises, and changes nothing, unless exactly
one open settlement was stamped, and it stamps the outbox row only where the outbox is unstamped):

```sql
DO $$
DECLARE stamped integer;
BEGIN
  UPDATE "EconomicSettlement" SET "valueKeyFingerprint" = '<12 hex from the boot log>'
  WHERE id = '<settlement id>' AND "valueKeyFingerprint" IS NULL
    AND status IN ('PENDING_DISPATCH', 'SUBMITTED', 'AWAITING_RECONCILIATION');
  GET DIAGNOSTICS stamped = ROW_COUNT;
  IF stamped <> 1 THEN
    RAISE EXCEPTION 'not stamped (% rows): already stamped, not open, or unknown id', stamped;
  END IF;
  UPDATE "EconomicOutbox" AS outbox SET "valueKeyFingerprint" = settlement."valueKeyFingerprint"
  FROM "EconomicSettlement" AS settlement
  WHERE settlement.id = '<settlement id>' AND outbox."settlementId" = settlement.id
    AND outbox."valueKeyFingerprint" IS NULL AND settlement."valueKeyFingerprint" = '<12 hex from the boot log>';
END $$;
```

The fingerprint is in the boot log only for a key of 32 or more characters (production requires that). For a shorter key the log
says it is withheld and this procedure is not available: replace the key with a proper one while nothing is open (steps 1-3), not
by hand-stamping.

A row that was stamped and claimed but never actually sent also stays blocked after a rotation until the old key is restored.

**Sale-back payouts are guarded too.** Each `PayoutRequest` records the key it was sent under (`valueKeyFingerprint`, `sendStartedAt`). A
payout stamped under another key is not sent, not read and not cancelled, no units are returned, and it stays `PENDING`/`PROCESSING` with
`AZOA_VALUE_KEY_MISMATCH` (`AZOA_VALUE_KEY_UNPROVEN` for an attempted payout with no stamp). Blocked payouts add to the same
`checks.valueKey.blockedRows` count and the guard logs Critical on each refusal. A blocked payout is recovered only by restoring the key that
sent it; there is no hand-stamp procedure for payouts. Two limits: (a) a `PENDING` payout sent by pre-stamp code that left no stored trace
(no `processedAt`, no receipt) reads as never attempted and takes the running key, so the step-2 drain (no `PENDING`/`PROCESSING` payouts before a
rotation) is what covers it; (b) never deploy a code change and rotate the key in the same window, because an old-code instance still running
sends without a stamp. The `/ready` count loads the open payout rows, which is fine at current volume.

**Unguarded (the value-key guard does not cover these; owed work).**

- NOT_FOUND handling on hold, fiat checkout and cash-out reads, and fungible creation keys.

Other keys: the hold-command door is not key-scoped (`Helpers/HoldCommandIdentity.cs:11`). Fiat checkout / payout request keys and
fungible creation (`Helpers/FungibleCreationIdentity.cs`) are not verified; treat them with the same caution.

## Hide QA fixture accounts in a demo (2026-12-01)

The live demo database also holds QA fixture accounts (ids starting `qa-`). One server setting hides them; nothing is deleted.

- **Set on the backend API service:** `Directory__HiddenAccountIdPrefixes=qa-` (ASP.NET reads `__` as `:`, so this is
  `Directory:HiddenAccountIdPrefixes`). Several prefixes: comma-separated, `qa-,demo-`. Restart the service; it is read once at startup.
- **Default empty:** unset means behaviour is unchanged. A prefix shorter than 3 characters is ignored (one startup warning
  names the count, never the value), so a typo cannot hide everyone.
- **What it hides, only:** the account in `/people` (list, paged, search), its "joined" card (the projector draws none and
  retracts an existing one within the 5-minute subject sweep), and every feed card it authored, for everyone but that account.
- **What it never touches:** sign-in, permissions, money, `GET users/{id}`, the account's own view of its own data. Members see no
  error and no badge.
- **Undo:** unset the variable and restart; retracted joined cards return when their account is next judged (next full sweep).
- Rationale and code: `ardanova-backend-api-mcp/api-server/src/ArdaNova.Application/Settings/AGENTS.md`.

## Cash-out intents held for review (2026-12-01)

- List: `GET /api/admin/cash-out-intents/review` (admin key plus verified admin assertion; oldest first, at most 200).
- Why one is parked: the node never answered for 24 h, or the send bound was reached (`Azoa:CashOut:MaximumAttempts`, default 8, half-the-age
  backoff with a 15 s minimum). During a node outage that can park an intent after roughly 16-30 minutes of continuous polling. A reopened intent
  that collides with another open one is also parked (`FAILED` + `NEEDS_REVIEW`, node status shown).
- Resolve: `POST /api/admin/cash-out-intents/{intentId}/resolve` with `{"reason":"..."}`. The node decides: `revealed` adopts its cash-out, `voided`
  ends the intent and tombstones the key. Needs `Azoa__EnableCashOut` on. A refused resolve answers 409: `consent_withdrawn` only when the node says
  `CONSENT_REQUIRED` (no operator exit yet, owed to AZOA), `node_refused` for a plain `FORBIDDEN` (check the member's consent, verification
  and access before retrying).
- Audit: one structured warning per resolution ("resolved by admin": intent, member, admin, outcome, reason, correlation id). An audit table is owed.

## Current state (2026-11-27) - read this first

Everything below this section is older history (2026-09 to 2026-10) and is kept for its
corrections; where it names a branch or a CI blocker, this section wins.

- **Branch:** `main`. Local `main` = `origin/main` (`f8180e6`, Mapster replacing AutoMapper) merged with the
  payment-integration closeout, the AZOA shared-contract / Identomat-deferral / access-link / receipt work
  (`e66c220`) and the 2026-11-27 review fixes. **Not pushed by the engineering lane**: the reviewer and the
  orchestrator publish `main`.
- **Branch disposition:** every `codex/*`, `loop1-4/*`, `phase3/*`, `release/*`, `wip/*`, `worktree-agent-*`,
  `flow-conductor` and `integrate/feed-phase2` branch has **zero commits that are not on `main`**
  (`git log main..<branch>` empty or `git cherry` all `-`). They are merged and can be deleted by the owner.
  Closed-unmerged: PR #12 (`cursor/serve-og-image-alias-ae16`, `/og-image.png` alias) - re-open if wanted.
- **PR #9** (`codex/payment-integration-closeout-20261101`): obsolete once `main` is pushed; its tip
  (`3352a20`) is an ancestor of `main`. Its two failing checks were (1) `Validate .NET API`: `AutoMapper 14.0.0`
  high-severity advisory in the audit step, fixed on `origin/main` by #23 (Mapster); (2) `Validate Next.js client`:
  `TS2322` in `src/lib/azoa-money/transport.ts` (`'not_sellable'` not in `MoneyRefusalCode`), fixed in `e66c220`.
  Close it by hand after the push; do not merge it.
- **Contract copies:** this repo's copy is now the **union** (LF endings): it keeps its newer value-key-rotation
  rule and `Admit-Before` rule 5, gains AZOA's section 12.1.4 and the `Admit-Before` row of the 12.1.1 table, and
  section 6 now matches the node (`IssueUnits` default, `Mint` refused for tenant keys, consent grant required,
  fee breakdown in the result). **The orchestrator should copy it byte-identically to the AZOA repo.**
- **Allocation kind:** `AzoaAllocationNodeAdapter` is registered (`Infrastructure/DependencyInjection.cs:147`) but
  the only caller, `AzoaAllocationService`, sends `Transfer` only and refuses anything else. The client enum lacked
  `IssueUnits` and defaulted the wire kind to retired `Mint`; fixed, and the adapter now refuses `Mint` locally.
  `AzoaGoldenPathE2ETests` (live-node only) still sends `Mint` and needs an asset and partition to be updated.
  The client also sends `Idempotency-Key` on handoff, which the node ignores (harmless).
- **Local gotcha:** `ardanova-client/node_modules` was stale (zod 3.25, broken `next`), giving 109 phantom
  `z.cuid()` TS errors (DEF-ARDA-05). `npm ci` from the lockfile fixes it.

### Owner-only release gates (unchanged by this work; nothing here releases them)

0. ~~Republish `azoa-sdk`~~ **CLOSED 2026-11-27.** `azoa-sdk@0.6.1` is published with the commercial exports; the client pins `^0.6.1`
   and the lockfile was regenerated with the podman `node:20-alpine` procedure (4-line change, `verify-azoa-sdk-pin` and
   `verify-lockfile-platform` pass). `tsc --noEmit` is clean and the full vitest suite passes (1079). Minted links now expire on a
   whole second so the SDK ride-along `exp` (Unix seconds) round-trips into verification.
1. Publish `main`, then close PR #9 and delete merged branches.
2. Shared-node migration, release-image publication and deployed readiness
   (`tracks/mvp-readiness-loop_20261026/PAYMENT-RELEASE-RUNBOOK-2026-11-01.md`, decision ledger `PAY-D03`).
3. Real-money activation: live provider credentials and explicit owner authorisation.
4. Set `CommercialLinks:HmacKey` (and name the environment) in every deployed environment: signed access links now
   refuse to mint without them (ARDA-COM-05). Minting is unavailable, not insecure, until set.
5. Identomat vendor credentials and client (DEF-ARDA-06): KYC stays on the AZOA custodial path until then.
6. Reconcile the two contract copies (above).

### Open items from the PR #24 review (2026-11-27, behaviour not changed)

- **Handoff idempotency key:** `AzoaCustodialAccountGateway.BeginHandoffAsync` sends `"handoff:" + (requestId ?? externalSubject)`,
  constant per user when `requestId` is null. If the node retains keys after a declined or expired handoff, that user can
  never start a new one. Confirm node retention before enabling handoff for real users.
- **Handoff delivery:** `ValidateHandoff` requires `Delivery == "operator_stub"`; handoff will be refused as unconfirmed the day the
  node enables real email delivery. Widen the check in the same release.
- **Owner decision:** `appsettings.json` defaults `OnRamp.Enabled` and `ClaimInvites.Enabled` to `true` in the base file, so they are
  on in Production unless an environment override sets them off.
- **Access-link canonical format is v2** (signs `returnUrl`; key info string `ardanova:commercial-link:v2`). Links minted before this
  change no longer verify; they are 2 hours at most, so nothing needs migrating.

### Review of the commercial work (2026-11-27)

Fixed: receipts attested caller-supplied units/class/chain proof (ARDA-COM-04); access-link key fell back to a public
key whenever the environment name was unset, reused the raw actor-assertion key and left `returnUrl` unvalidated
(ARDA-COM-05); the Identomat endpoint invented a vendor session once keys were set (ARDA-COM-06).
Left, recorded: stateless access links (DEF-ARDA-07), issuer-attested invoice `pay` (DEF-ARDA-08), allocation/sale-only
receipts and a vestigial receipt form (DEF-ARDA-09). Money paths checked and sound: subject comes from the session
(`money.ts` `subjectProcedure`, controllers use `ClaimTypes.NameIdentifier`), the client-priced sale endpoint is
refused, node reads fail closed (typed NOT_FOUND only), ArdaNova terminates no payment webhook (the AZOA node does).

**Written 2026-09-07. Revised 2026-09-08 (Wave 0 remediation).** State of the
tree, the blockers that make "green locally" untrue in CI, and the corrections
owed to earlier commit messages. Read this before believing any checkbox in
[`tracks.md`](tracks.md).

- Branch: `codex/azoa-security-hardening`. **HEAD moves — read it, do not trust a
  hash transcribed here:** `git log --oneline -1`. The wave-0 documentation-truth
  commit is `ea9b9d1`; further wave commits have landed on top of it since.
- Working tree: **clean** apart from untracked `.omc/` agent scratch. The
  security-hardening pass that earlier revisions of this file described as
  "81 uncommitted paths — do not commit them blind" was committed by `ea9b9d1`
  itself; see §3.

> ### Correction to `ea9b9d1`'s commit message (recorded 2026-09-08)
>
> That message claimed: _"Restored ^0.3.0 and the lockfile so package.json:61 and
> package-lock.json:33,4942-4944 match what RUNBOOK sections 1-2 already
> document."_ **The lockfile half of that sentence is false.**
> `git show --stat ea9b9d1 -- ardanova-client/package-lock.json` returns empty —
> the file is not in the commit — and the lines it cites as proof read `^0.1.0`
> and `azoa-sdk-0.1.0.tgz`, the opposite of the claim.
>
> No control was lost (the tree was already in that state, and §§1–2 have always
> described it correctly), but a reader trusting the message would conclude that
> publishing the SDK alone turns CI green. It does not: the lockfile must be
> regenerated too.
>
> **The prose is no longer what carries this.**
> `ardanova-client/scripts/verify-azoa-sdk-pin.mjs` now checks the claim
> mechanically, at both seams that can act on it — CI runs it **before** `npm ci`
> (`.github/workflows/ardanova-client-image.yml:85`), and it is the first step of
> the release gate (`ardanova-client/scripts/frontend-release-check.mjs:21`).
> Regression tests: `ardanova-client/src/lib/dependencies/azoa-sdk-pin.test.ts`.

> ### Correction to the Wave 0 remediation's own thesis refutation (recorded 2026-09-08)
>
> That remediation refuted a thesis finding by writing: _"The only surface in the
> client that renders a raw wallet address or GUID is `admin/kyc/page.tsx` ... so a
> non-crypto sponsor cannot reach it."_ The admin gate half is true and still holds
> (`ardanova-client/src/app/admin/kyc/page.tsx:96` redirects a non-`ADMIN` session
> server-side, and the unbind action re-checks at `:53`). **The refutation was
> scoped narrower than the test it answered, and read as complete.**
>
> The product test names six things, not one: _a wallet address, a mnemonic, a gas
> fee, **a chain name**, a signed challenge, or the word "token" where
> "funds"/"stake"/"units" would do._ Only the address clause was checked. The
> chain-name clause was violated on an **ungated** page —
> `src/app/credentials/[id]/page.tsx`, a `"use client"` component with no role
> check, and the page on which a worker reads the tier they earned. It rendered
> "Blockchain Status", "Minted on Algorand", "This credential is verified on the
> Algorand blockchain", "On-chain data matches platform records", "Algorand
> Standard Asset", "ASA #", raw mint/revoke transaction hashes and a raw creator
> address. The defect predates the wave (`17ec01d` / `37ea5a7` / `f01d71c`); what
> the wave added was the impression it had been swept away.
>
> **The prose is no longer what carries this either.**
> `ardanova-client/scripts/verify-product-vocabulary.mjs` parses every member-facing
> `.ts`/`.tsx` under `src/app` and `src/components` and fails the build when a chain
> name, a wallet, a mint, a hash, a mnemonic, a gas fee or the word "token" appears
> in a span a person can read. Enforced at **both** seams: its own CI step, which
> runs after `npm ci` so TypeScript's parser is available
> (`.github/workflows/ardanova-client-image.yml:94`), and the release gate
> (`ardanova-client/scripts/frontend-release-check.mjs:22`, exposed as
> `npm run verify:vocabulary`). Regression tests:
> `ardanova-client/src/lib/product-vocabulary.test.ts` — including a fixture holding
> the exact copy that shipped, which the guard must reject, and a real-tree case
> asserting it walked >100 files so it cannot pass by scanning nothing.
>
> Fixing it turned up 42 violations across 17 files, not one page: "Token units",
> "TOKEN SUPPLY BREAKDOWN", "Project-token allocation", "Token burns", "Founder
> Burn", "Platform token", "e.g., Web3 Developer Workshop". All are now the
> member's words — units, stake, balance, write-off. The screens read those words
> through `src/lib/credentials/credential-proof.ts`, next to the same-shaped
> `src/lib/commerce/on-ramp-status.ts`.
>
> **What this guard does not cover, stated so it is not read as complete a second
> time:** it scans rendered surfaces only. `src/lib` is excluded, because it mixes
> member copy with operator tooling that must say what it means
> (`lib/commerce/migration-preflight.ts` is a database preflight run from a
> terminal, and legitimately says "on-chain assetId"). The copy modules under
> `src/lib` are covered instead by their own vocabulary tests —
> `lib/commerce/on-ramp-status.test.ts` and
> `lib/credentials/credential-proof.test.ts`. `src/app/admin/**` is excluded because
> `ardanova-client/src/app/admin/layout.tsx:26` is a server component that redirects
> any non-`ADMIN` session, gating the whole segment before a page renders — the
> exclusion is worth exactly as much as that line, and no more. Nothing outside
> `ardanova-client` was scanned: the .NET API, the game SDK and the AI client have
> not been swept for this vocabulary.

---

## 1. Open item — `azoa-sdk@0.4.0` is unpublished, so `npm ci` cannot work

This is the single blocker that makes local success misleading.

> ### Correction to this section's own evidence (recorded 2026-09-08, L0.7)
>
> An earlier revision of this row read _"Publishing is blocked on a credential,
> not on work — `npm whoami` → `E401 Unauthorized`."_ **Re-checked and no longer
> true:** `npm whoami` now resolves to `jadeoni-az` — a valid `_authToken` for
> `registry.npmjs.org` is present locally. The remaining blocker is narrower and
> unchanged in substance: `npm view azoa-sdk@0.4.0 version` still 404s, because
> nobody has run `npm publish` from `oasis-sleek/sdk/azoa-wallet` yet. That publish
> is AZOA's lane, not ArdaNova's, and this session's own operating rules forbid
> running `npm publish` or any other command that writes to a remote regardless of
> whether the credential works — so a working `npm whoami` does not shorten the
> path here. **OI-01 stays recorded as blocked-on-operator**, on the publish
> itself rather than on obtaining a token.

**Evidence (re-verified 2026-09-08):**

| Fact                                                                                                                                                                                                                                                                                | Where                                                                                                                                                         |
| ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| The client pins `"azoa-sdk": "^0.4.0"`                                                                                                                                                                                                                                              | `ardanova-client/package.json:62`                                                                                                                             |
| The registry has only `0.1.0, 0.2.0, 0.2.1, 0.2.2`                                                                                                                                                                                                                                  | `npm view azoa-sdk versions --json`                                                                                                                           |
| The publishable source is **0.4.0**, and exists only locally                                                                                                                                                                                                                        | `oasis-sleek/sdk/azoa-wallet/package.json` → `"version": "0.4.0"`                                                                                             |
| Publishing is blocked on the package not existing yet, not (any longer) on a credential                                                                                                                                                                                             | `npm view azoa-sdk@0.4.0 version` → `404 Not Found`; `npm whoami` → `jadeoni-az` (`OI-01`)                                                                    |
| **Fixed 2026-09-08:** the pin used to read `^0.3.0`. npm's caret is minor-locked below 1.0, so `^0.3.0` means `>=0.3.0 <0.4.0` and could **never** have accepted the 0.4.0 that is the thing being published — publishing would have left CI red with an error blaming the registry | `scripts/verify-azoa-sdk-pin.mjs` `satisfies()`; regression test `azoa-sdk-pin.test.ts` "rejects a caret pin that the version being published cannot satisfy" |
| The lockfile still declares and resolves `0.1.0`                                                                                                                                                                                                                                    | `ardanova-client/package-lock.json:33` (`"azoa-sdk": "^0.1.0"`) and `:4942-4944` (`resolved: .../azoa-sdk-0.1.0.tgz`)                                         |
| Local installs only work through a machine-local symlink                                                                                                                                                                                                                            | `ardanova-client/node_modules/azoa-sdk -> /c/Users/atooz/Programming/Projects/oasis-sleek/sdk/azoa-wallet/`                                                   |
| CI installs with `npm ci`                                                                                                                                                                                                                                                           | `.github/workflows/ardanova-client-image.yml:88`                                                                                                              |
| CI checks the pin **before** that install                                                                                                                                                                                                                                           | `.github/workflows/ardanova-client-image.yml:85`                                                                                                              |

**Why it fails twice over.** `npm ci` refuses to run at all when
`package.json` and `package-lock.json` disagree (`^0.4.0` vs `^0.1.0`) — it exits
`EUSAGE` before touching the network. Fix only the lockfile mismatch and it then
fails again on the registry, because `0.4.0` does not exist there. Both halves
have to close, and `npm run verify:sdk-pin` names whichever is still open rather
than leaving `npm ci` to fail with an error that points at neither.

**`npm link` is invisible to git.** The symlink above lives in
`node_modules/`, which is gitignored and machine-local. Nothing about the
"client `tsc` exit 0, 210 tests passing" result recorded in `f2e4bc5` is
reproducible from a clean clone. **Green locally is not green in CI, and this
branch's frontend leg should be treated as red until item 2 closes.** The
release gate now says so out loud instead of leaving it to this document:
`npm run verify:sdk-pin` (and therefore `npm run release:check`) exits non-zero
while the pin, the lockfile and the install disagree.

---

## 2. Open item — regenerate `package-lock.json` once 0.4.0 ships

> **Superseded 2026-10-26:** `azoa-sdk@0.5.0` is published and pinned; this
> section is history. The next SDK step is 0.6.0 (money/react subpaths), which is
> **blocked on its security fix round** — see the decisions ledger
> (`conductor/tracks/mvp-readiness-loop_20261026/DECISIONS-LEDGER.md`). For the
> lockfile failure mode that is still live, see §2a.

Ordered, and only in this order:

1. Publish `azoa-sdk@0.4.0` from `oasis-sleek/sdk/azoa-wallet` (AZOA's lane).
   Blocked on `OI-01`: the version has never been published (`npm view
azoa-sdk@0.4.0 version` → 404). Not blocked on the credential any more — see
   the correction above — but still an operator step no agent session may take
   on this branch (network-write commands are disallowed here).
2. In `ardanova-client`: `npm install azoa-sdk@^0.4.0` to rewrite
   `package-lock.json` (it must resolve `.../azoa-sdk-0.4.0.tgz`).
3. Commit the lockfile.
4. Verify from a **clean clone with no `npm link`**: `npm ci` then `npm run build`.
   Until step 4 passes, the CI image build stays broken.

`npm run verify:sdk-pin` reports which of these is still outstanding, in this
order. When it exits 0 from a clean clone, the item is closed — that check is
the closing condition, not a re-reading of this section.

Interim option if publishing must wait: unlink and pin the last published
version, accepting that the renamed `user`/`action` SDK exports the client now
calls are absent from `0.2.2` — i.e. the client would not typecheck. There is no
correct halfway state; publish is the fix. **Do not "fix" this by hand-editing
the lockfile:** there is no integrity hash for a version that was never
published, and a fabricated one fails at install with a checksum error instead
of the honest `EUSAGE` it fails with today.

**OI-04 — recorded here, in the other repo (2026-09-08).** AZOA's
`oasis-sleek/frontend/src/app/(dashboard)/admin/fiat-reversals/page.tsx:27` hand-rolls a
`FiatReversalView` interface that duplicates a type the SDK already exports —
`sdk/azoa-wallet/src/api/client.ts:1807`, re-exported at `sdk/azoa-wallet/src/index.ts:180`,
already present in the built `dist/index.d.ts` that ships today. A `TODO(OI-04)` at that
line names the SDK type to swap in. **This is not the same blocker as OI-01**: that
frontend consumes the SDK via `"azoa-sdk": "file:../sdk/azoa-wallet"` (a sibling directory
in the same repo), not the published npm package, so nothing there waits on the 0.4.0
publish above. What the swap actually needs — and why this pass left a `TODO` instead of
doing it — is a `tsc --noEmit` to confirm several fields that differ optional-vs-nullable
between the two shapes (e.g. `statusReason?: string | null` locally vs. the SDK's
`statusReason: string | null`) don't break callers, and this item's rules forbid running
`tsc`. Track it alongside OI-01 because both are "finish the SDK v0.4.0 story," not because
one is gating the other.

---

## 2a. Client lockfile platform drift (live failure mode)

**Symptom:** Ardanova-Client builds fail on Railway with `npm ci` `EUSAGE` —
`Missing: @emnapi/core@1.11.1 from lock file` — while Railway keeps serving the
last good build, so the site looks fine and nothing alerts. This happened for
**7 consecutive builds (2026-10-26 06:52 → 2026-10-27 17:38)**.

**Cause:** npm on **Windows** never writes the nested, exact-pinned dependencies
of the wasm32 optional bindings (`@rolldown/binding-wasm32-wasi`,
`@tailwindcss/oxide-wasm32-wasi`, …). Any `npm install` on Windows that rewrites
`package-lock.json` drops them; the Linux builder then resolves those bindings to
the hoisted copy (e.g. `@emnapi/core@1.11.2` for a `1.11.1` pin) and refuses.

**Guard:** `npm run verify:lockfile-platform`
(`ardanova-client/scripts/verify-lockfile-platform.mjs`, tested by
`src/lib/dependencies/lockfile-platform.test.ts`, and run by CI before `npm ci`).
It names every binding dependency that would not resolve.

**Fix — regenerate on the builder's platform, never on Windows:**

```powershell
podman run --rm -v "C:\Users\atooz\Documents\Escherbridge\ardanova\ardanova-client:/app" -w /app node:20-alpine `
  sh -c "npm i -g npm@^11 && npm install --package-lock-only"
# confirm with the builder's own npm, without writing Linux node_modules over the Windows ones:
podman run --rm -v "C:\Users\atooz\Documents\Escherbridge\ardanova\ardanova-client:/app" -w /app node:20-alpine `
  sh -c "npm i -g npm@^11 && npm ci --dry-run"
```

Then commit `package-lock.json` alone and confirm the deploy actually lands:
`/api/health` on the client reports `commit`, and `railway deployment list
--service Ardanova-Client --environment production` shows `SUCCESS`, not the
previous build still serving.

---

## 3. The security-hardening pass — **landed in `ea9b9d1`**, no longer uncommitted

Until 2026-09-08 this section read _"The ~81 uncommitted files — do not commit or
modify"_. That was already untrue when it was last edited: `ea9b9d1` committed
these very files and edited this file in three other places without touching this
heading. Nothing here is outstanding work; the list is kept as a map of what that
commit contains.

**New, untracked — the fail-closed value gate**

- `ArdaNova.Application/Services/{Interfaces/IAzoaValueEligibilityService.cs,Implementations/AzoaValueEligibilityService.cs}`
  — `RequireReadyAsync(userId, action, ct)`: "fails closed unless identity,
  approved verification, avatar, and managed-account evidence are all ready."
- Tests: `AzoaValueEligibilityServiceTests`, `ProjectMemberServiceTests`,
  `SwapServiceTests`, `CollaborationActorBoundaryTests`,
  `OpportunityActorBoundaryTests`, `ProjectMemberValueBoundaryTests`,
  and frontend `base-client.test.ts`, `collaboration-identity.test.ts`,
  `opportunity-identity.test.ts`.
- `.omc/artifacts/`, `.omc/notepads/`, `.omc/state/` — agent scratch state, not
  product code.

**Modified, tracked**

- 11 controllers and 8 application services wired to the new eligibility gate,
  plus economic-outbox lease/dispatch changes and actor-boundary test updates.
- Client: `base-client.ts`, tRPC routers (`chat`, `notification`, `opportunity`,
  `swap`), `server/auth/config.ts`, `project-create-contract.ts`, several pages
  and components, `.env.example`, `env.js`.

> ✅ **Resolved.** The staging hazard this section used to warn about — seven
> tracked files referencing `IAzoaValueEligibilityService` while the two files
> that _define_ it were untracked, so `git commit -a` would have produced a tree
> that does not build — no longer applies: `ea9b9d1` staged the new files
> explicitly and the interface is tracked. Kept here because the failure mode
> recurs whenever a new interface and its callers land in one pass.

---

## 4. Terminology — what the AZOA rename did and did not touch

`f2e4bc5` adopted AZOA's **avatar → user** / **quest → action** rename on the
**contract surface only**.

| Renamed                                                                                                                                                                                                                                                 | Deliberately unchanged                                                                                                                                             |
| ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `/api/user/register` — **no longer called from ArdaNova production code.** The `AzoaPublicNodeClient` transport and the whole self-sovereign path were deleted in Wave 0; the route survives only in the E2E fixture (`AzoaGoldenPathE2ETests.cs:240`). | `AzoaQuestNodeAdapter`, `AzoaQuestNodeClient`, `IAzoaQuestAuthoringService`. `IAzoaAvatarService`/`AzoaAvatarService` were **deleted**, not merely left unrenamed. |
| `/api/action*` (`AzoaCustodialNodeClient.cs:78` — `QuestPrefix = "/api/action"`)                                                                                                                                                                        | `User.azoaAvatarId` (`database-architecture.dbml:84`)                                                                                                              |
| `POST /api/allocation/{userId}`                                                                                                                                                                                                                         | `Azoa:QuestApiKey`, `ArdaNova.Application/Azoa/Quests/`                                                                                                            |
| Wire field `userId` — `[JsonPropertyName("userId")] public string? AvatarId` in `AzoaCustodialAccountGateway.StatusWire`                                                                                                                                |                                                                                                                                                                    |

The `[JsonPropertyName]` pin is the whole point of the commit: without it,
`System.Text.Json` silently yielded `null` for the renamed field, tripping the
readiness invariant and failing every money-moving action closed with no error
surfaced anywhere.

**Track slugs were renamed** to match contract §10:
`azoa-avatar-onboarding` → `azoa-user-onboarding`,
`azoa-quest-authoring` → `azoa-action-authoring`.

---

## 5. Contract sync

`ARDANOVA-AZOA-INTEGRATION-CONTRACT.md` must be **byte-identical** in both repos.
It had drifted again after `f2e4bc5`: AZOA landed `c089268` (article agreement)
and `d58d14b` (`ActionDefinition` suffix leaks + stale path citations) on its
copy only. Resynced from AZOA's copy on 2026-09-07; `diff` is now empty.

Check it whenever either side changes:

```sh
diff oasis-sleek/conductor/ARDANOVA-AZOA-INTEGRATION-CONTRACT.md \
     ardanova/conductor/ARDANOVA-AZOA-INTEGRATION-CONTRACT.md
```

---

## 6. Do not plan against these AZOA primitives yet

Two AZOA Phase-5 primitives are **committed but not enabled**, with design tracks
dated `20260906`:

- **Governance** — the tally counts raw holons, which is a live Sybil hole.
- **Credential revocation** — inert.

Neither is usable from ArdaNova. Nothing in this tree should describe them as
available. (ArdaNova's own credential `REVOKED` status in tracks 01/07 is a
separate, ArdaNova-side concept — don't conflate them.)

**Governance is off-chain by decision, not just by readiness (Q6, 2026-09-07).** Even once
AZOA's on-chain governance primitive is hardened (`W9.2` in
`ardanova-production-readiness-waves_20260907`), ArdaNova does not plan to move its vote of
record onto it: ArdaNova **is** its own vote of record, one member one vote, computed
server-side from the authenticated actor and a held membership credential (`W9.1`). AZOA
governance therefore stays gated from ArdaNova's path permanently, not provisionally — see
`conductor/product.md` "Governance."

---

## 7. Known documentation debt

- Most tracks `01`–`23` still lack OKF frontmatter (`type:`). Per convention it
  is added lazily when a file is touched; a bulk rewrite was deliberately not
  done. Newly touched files (`product.md`, `index.md`,
  `azoa-provider-adapter/spec.md`) now carry it.
- Checkbox drift is widespread outside Phase E: the AZOA tracks were reconciled
  against disk on 2026-09-07, tracks `01`–`23` were **not**.
- `conductor/.conductor_session_log` stops at 2026-06-28 and no longer reflects
  edits to this tree.
- **Owned by the source lane, not this one:** seven C# files cite the old track
  slugs in doc-comments and now point at directories that no longer exist —
  `DependencyInjection.cs:135,136`, `AzoaQuestDtos.cs:7`,
  `AzoaQuestNodeAdapter.cs:17`, `AzoaQuestAuthoringService.cs:12`,
  `AzoaQuestSignalService.cs:11`, `IAzoaQuestAuthoringService.cs:9`,
  `IAzoaQuestSignalService.cs:8` — the exact set returned by
  `grep -rl "azoa-avatar-onboarding\|azoa-quest-authoring" --include=*.cs`.
  (`AzoaAvatarDtos.cs`, `AzoaAvatarService.cs`
  and `IAzoaAvatarService.cs` were on this list until Wave 0 deleted the files
  outright, so their citations are gone rather than fixed.) Update
  `azoa-avatar-onboarding` → `azoa-user-onboarding` and `azoa-quest-authoring` →
  `azoa-action-authoring` in those comments when the source tree is next touched.
  Left untouched here deliberately: several of those files are mid-edit in the
  uncommitted security pass.

## 8. Exchange admission deadline (`Admit-Before`) — the flag and the rollback order

`Azoa:Exchange:NodeEnforcesAdmitBefore` (default `false`) is the ONLY thing that lets ArdaNova treat a node
NOT_FOUND after an unanswered exchange send as "nothing was taken". While it is false, sponsorship holds,
fails and voids and the outbox worker's terminal closes stay open (Critical "value MAY have moved" alerts)
instead. Rationale: `ardanova-backend-api-mcp/api-server/src/ArdaNova.Application/Services/Implementations/AGENTS.md`
§Node proof.

- **Turning it on:** deploy the node that enforces the header (oasis-sleek 06abcd6c or later; a malformed
  `Admit-Before` must answer 400), wait at least W (5 min) plus the node's shutdown timeout so every send
  stamped before the deploy is past its deadline, then set the flag `true` and redeploy ArdaNova. The boot
  log line `node enforcement attested: True` confirms it.
- **Rolling the node back past 06abcd6c:** set the flag `false` and redeploy ArdaNova FIRST, then roll the
  node back. In the other order, a BFF still trusting NOT_FOUND talks to a node that no longer refuses late
  admissions.
- **Value key:** never rotate it while a settlement is `PENDING_DISPATCH`, `SUBMITTED` or `AWAITING_RECONCILIATION`
  (receipts are scoped to the admitting key). Rows are stamped per row and blocked, not sent, under another key; see
  "Rotating the AZOA value key".
