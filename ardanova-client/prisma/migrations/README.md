# Prisma migration contract

`20260718000000_schema_baseline` is immutable after its first application. It
creates the complete schema for a new database and can be marked applied only
when an existing database has independently passed the matching catalog review.

Every later change belongs in a new timestamped directory. Production uses
`prisma migrate deploy`; `db push` and `migrate dev` are local-only tools. See
`documentation/GATED_COMMERCE_MIGRATION_RUNBOOK.md` for the two supported
bootstrap paths and the required before/after evidence. The commerce preflight
does not prove full-baseline equivalence; established databases also require a
reviewed complete Prisma diff before `migrate resolve`.

## Deploys

The client container starts with `scripts/start-with-migrations.sh`: it runs
`prisma migrate deploy` (CLI pinned to `package.json`, installed in the image at
`/opt/prisma-cli`) and only then `exec`s the server.

- **Failure:** the script exits non-zero before the server listens, so the new
  deployment never becomes healthy. Prisma records the migration as failed in
  `_prisma_migrations`; every later start refuses to deploy (P3009) until an
  operator restores or resolves it by hand. Never auto-`resolve`.
- **Old deployment keeps serving only if Railway waits for health.** The
  `Ardanova-Client` service must have healthcheck path `/api/health`; without
  one Railway swaps traffic as soon as the container starts.
- **Concurrency:** `migrate deploy` takes a Postgres advisory lock, so several
  replicas starting at once apply each migration once.
- **Baseline:** `migrate deploy` never baselines. A database without Prisma
  history fails with P3005; adopt it via the gated runbook first.
- **Signal:** `GET /api/health` includes `schema`: `ready` (every shipped
  migration applied), `pending`, or `unknown` (check failed). Cached 30 s.
- **Backup:** a migration that is not purely additive needs a reviewed plan and
  a fresh custom-format `pg_dump` (verify with `pg_restore --list`) before it
  merges, because merging to `main` now applies it.

Incident 2026-11-30: two migrations were never applied to the released DB
(deploys did not migrate), so the backend failed with `42P01`/`42703`. Applied
by hand after a `pg_dump`; this entrypoint now applies them on every deploy.

## Expand, then use

The client applies migrations; the backend deploys on its own and EF selects every column it maps.
So a schema change ships as two merges: the migration (no backend file), then, once it shows
applied in `_prisma_migrations` on the live database, the EF mapping. The backend's `/ready` reports
not-ready until its `RequiredMigrationReadiness.RequiredMigration` is applied.

Deploy a migration in a quiet window: migrations set `lock_timeout` to 5 s, so a long-running
transaction makes the migration fail rather than wait.

If a migration fails on deploy (`_prisma_migrations` shows it unfinished and later starts stop with
P3009), the whole file rolled back with it. Find and clear the cause (for example the blocking
transaction), then mark it rolled back and redeploy, for example:

    npx prisma migrate resolve --rolled-back 20261201000000_production_readiness_money_records

Applying a migration by hand? Use `psql -1 -f <file>` so it runs as one transaction like Prisma
runs it: without `-1`, `SET LOCAL lock_timeout` only warns and has no effect.

## Raw-SQL-only objects

Prisma cannot express these in `schema.prisma`, and `prisma migrate diff` ignores them, so the drift check stays clean with them present.
They exist only in a migration file; this list is their record. Never drop one by running `db push` or `migrate dev` against a shared database.

- `CashOutIntent_userId_open_key` (migration `20261203000000_cash_out_one_open_per_member`): one open cash-out per member.
  `CREATE UNIQUE INDEX ... ON "CashOutIntent" ("userId") WHERE state NOT IN ('PAID','FAILED','VOIDED','REVERSED')`. "Open" is every
  non-terminal state, so a state added later counts as open by default. The migration first raises a readable exception if a member
  already has two open intents. The backend admits and reopens under a per-member advisory lock and holds a would-be second open intent
  as `FAILED` + `NEEDS_REVIEW` (see `Implementations/AGENTS.md` section Cash-out intent); an admission that still hits the index answers
  "already in progress". The build is not `CONCURRENTLY` (it cannot run inside Prisma's transaction): it takes a SHARE lock that blocks
  writes to `CashOutIntent` while it builds. That is instant while the table is empty (it is in production); at larger sizes it would
  block cash-out writes for the build, so build it by hand with `CREATE UNIQUE INDEX CONCURRENTLY` first and let the migration's
  `IF NOT EXISTS` skip it.

## Owed

Nothing is owed at present.

## Manual rollback of a SUCCESSFUL apply: 20261203000000_cash_out_one_open_per_member

Run in one transaction (`psql -1`). Loses nothing: the index holds no data of its own.

    DROP INDEX IF EXISTS "CashOutIntent_userId_open_key";
    DELETE FROM _prisma_migrations WHERE migration_name = '20261203000000_cash_out_one_open_per_member';

Do this before rolling the backend back to a build older than `b9f5489` (that code can reopen a second open intent and would hit the index).

## Manual rollback of a SUCCESSFUL apply: 20261202000000_money_records_rearm_terms_stamp

`prisma migrate resolve --rolled-back` is only for a migration that FAILED (the file rolled back as one transaction). To undo one that
applied, run this in one transaction (`psql -1`), then `DELETE FROM _prisma_migrations WHERE migration_name = '20261202000000_money_records_rearm_terms_stamp'`.
Safe only while nothing uses the objects (empty tables, unused columns):

    DROP TABLE IF EXISTS "ReleaseTermsAcknowledgement";
    DROP TABLE IF EXISTS "ReleaseMandateRearmEvent";
    ALTER TABLE "PayoutRequest" DROP COLUMN IF EXISTS "valueKeyFingerprint", DROP COLUMN IF EXISTS "sendStartedAt";
    ALTER TABLE "CashOutIntent" DROP COLUMN IF EXISTS "attemptCount";

Dropping a table drops its indexes and foreign keys with it.

Only use `--rolled-back` when the file really did roll back (it runs as one transaction, so a failed
file leaves nothing behind); never `--applied` a migration that did not finish.
