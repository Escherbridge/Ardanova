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

Prisma has no model for a partial index, so `schema.prisma` and the DBML cannot name one. `prisma migrate diff`
(the CI step "Assert migrations match schema.prisma") does not see it either: verified on 20261202000000, where
`CashOutIntent_userId_open_key` (`UNIQUE (userId) WHERE state NOT IN (PAID, FAILED, VOIDED, REVERSED)`) exists in the
shadow database and the diff still exits 0. Rules for such an object:

- Write it in the migration SQL with `IF NOT EXISTS`, name it in a comment beside the model it guards, and list it here.
- Never let a later `prisma migrate dev` "fix" it: its absence from `schema.prisma` is expected, not drift.
- Only labels that already exist may appear in the predicate (a label added in the same migration cannot be used there).

Raw-SQL-only today: `CashOutIntent_userId_open_key`, one open cash-out per member.

Only use `--rolled-back` when the file really did roll back (it runs as one transaction, so a failed
file leaves nothing behind); never `--applied` a migration that did not finish.
