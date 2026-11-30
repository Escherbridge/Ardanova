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
