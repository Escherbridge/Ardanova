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
- `Post_lastActivityAt_id_live_idx` (migration `20261204000000_feed_subjects_activity_expand`): `CREATE INDEX ... ON "Post" ("lastActivityAt" DESC, "id" DESC) WHERE "retractedAt" IS NULL`.
  Serves the unified feed's keyset scan over live cards. Not `CONCURRENTLY` (cannot run inside Prisma's transaction): it takes a SHARE lock
  that blocks writes to `Post` while it builds. `Post` holds about 21 rows in production, so that is instant; at larger sizes build it by hand
  with `CREATE INDEX CONCURRENTLY` first and let the migration's `IF NOT EXISTS` skip it. Every existing row has `lastActivityAt` NULL
  (sorts first under DESC) until the backfill sets it.

- `Tag_kind_check` and `Tag_colorToken_check` (migration `20261204120000_tag_metadata_and_industry_categories`): `CHECK` constraints on `"Tag"`.
  `kind` must be `INDUSTRY`, `SKILL`, `TOPIC` or `IMPACT_AREA`; `colorToken` must be null or one of the ten palette tokens in
  `src/lib/taxonomy/tag-reference.ts`. `kind` is `VARCHAR(16)` rather than an enum so adding a kind is a one-line `CHECK` change, and so the
  running backend (which reads every `TaxonomyTerm` into an enum-typed list) can never meet a value it cannot parse. `tag-reference.test.ts`
  compares both lists with the migration text.

## Owed

- Partial unique index `("subjectKind", "subjectId") WHERE "subjectKind" <> 'NOTE'` on `Post` (one canonical card per object; raw-SQL-only, add it to the list above when it ships).
  Deliberately NOT in `20261204000000_feed_subjects_activity_expand`: existing rows hold several cards per object and the backfill that
  picks one canonical card has not run, so running code could violate it. Ships only after the backfill and the projector change, with a
  guard that raises a readable error when a duplicate remains.

## Manual rollback of a SUCCESSFUL apply: 20261208000000_post_subject_index

Run in one transaction (`psql -1`). Loses nothing (an index); list pages and card lookups fall back to scanning `Post`:

    DROP INDEX IF EXISTS "Post_subjectKind_subjectId_idx";
    DELETE FROM _prisma_migrations WHERE migration_name = '20261208000000_post_subject_index';

## Manual rollback of a SUCCESSFUL apply: 20261207000000_skill_taxonomy

Run in one transaction (`psql -1`). Loses the skill tree, every custom skill members added, and the skill-to-node links; the original text in `UserSkill.skill` and `Opportunity.skills` is untouched, so nothing a member typed is lost. Roll the backend back first if it already maps these tables:

    ALTER TABLE "UserSkill" DROP COLUMN IF EXISTS "skillNodeId";
    DROP TABLE IF EXISTS "OpportunitySkill";
    DROP TABLE IF EXISTS "SkillNode";
    DROP TYPE IF EXISTS "SkillStatus";
    DROP TYPE IF EXISTS "SkillTier";
    DELETE FROM _prisma_migrations WHERE migration_name = '20261207000000_skill_taxonomy';

## Manual rollback of a SUCCESSFUL apply: 20261207010000_geospatial_place

Run in one transaction (`psql -1`). Loses every saved place and work mode. Roll the backend back first if it already maps them:

    DROP INDEX IF EXISTS "Project_placeId_idx", "ProjectTask_placeId_idx", "Opportunity_placeId_idx", "Guild_placeId_idx", "Event_placeId_idx", "User_homePlaceId_idx";
    ALTER TABLE "Project" DROP COLUMN IF EXISTS "workMode", DROP COLUMN IF EXISTS "placeId";
    ALTER TABLE "ProjectTask" DROP COLUMN IF EXISTS "workMode", DROP COLUMN IF EXISTS "placeId";
    ALTER TABLE "Opportunity" DROP COLUMN IF EXISTS "workMode", DROP COLUMN IF EXISTS "placeId";
    ALTER TABLE "Guild" DROP COLUMN IF EXISTS "workMode", DROP COLUMN IF EXISTS "placeId";
    ALTER TABLE "Event" DROP COLUMN IF EXISTS "placeId";
    ALTER TABLE "User" DROP COLUMN IF EXISTS "homePlaceId", DROP COLUMN IF EXISTS "travelRadiusKm";
    DROP TABLE IF EXISTS "Place";
    DROP TYPE IF EXISTS "WorkMode";
    DELETE FROM _prisma_migrations WHERE migration_name = '20261207010000_geospatial_place';

## Manual rollback of a SUCCESSFUL apply: 20261206000000_azoa_status_checked_at

Run in one transaction (`psql -1`). Loses only the cached "last read" times; the next status read rewrites them. Roll the backend back first if it already maps the column:

    ALTER TABLE "User" DROP COLUMN IF EXISTS "azoaStatusCheckedAt";
    DELETE FROM _prisma_migrations WHERE migration_name = '20261206000000_azoa_status_checked_at';

## Manual rollback of a SUCCESSFUL apply: 20261205000000_feed_intro_and_activity_text

Run in one transaction (`psql -1`). Loses only what members wrote into these two columns (intro-prompt dismissal times and activity text). Roll the backend back first if it already maps them:

    ALTER TABLE "FeedActivity" DROP COLUMN IF EXISTS "text";
    ALTER TABLE "User" DROP COLUMN IF EXISTS "introDismissedAt";
    DELETE FROM _prisma_migrations WHERE migration_name = '20261205000000_feed_intro_and_activity_text';

## Manual rollback of a SUCCESSFUL apply: 20261204000000_feed_subjects_activity_expand

Run in one transaction (`psql -1`), before anything writes the new columns or `FeedActivity` (the backfill and the EF mapping do; dropping loses what they wrote):

    DROP TABLE IF EXISTS "FeedActivity";
    DROP INDEX IF EXISTS "Post_lastActivityAt_id_live_idx";
    ALTER TABLE "Post" DROP COLUMN IF EXISTS "subjectKind", DROP COLUMN IF EXISTS "subjectId", DROP COLUMN IF EXISTS "lastActivityAt",
      DROP COLUMN IF EXISTS "activityState", DROP COLUMN IF EXISTS "activityCount", DROP COLUMN IF EXISTS "snapshot";
    DROP TYPE IF EXISTS "FeedSubjectKind";
    DELETE FROM _prisma_migrations WHERE migration_name = '20261204000000_feed_subjects_activity_expand';

Dependency order: the table (and its foreign keys) first, then the columns that use the enum, then the enum. Dropping a column drops the
partial index if it was not already dropped. Roll the backend back first if it already maps these columns.

## Manual rollback of a SUCCESSFUL apply: 20261204120000_tag_metadata_and_industry_categories

Run in one transaction (`psql -1`), then `DELETE FROM _prisma_migrations WHERE migration_name = '20261204120000_tag_metadata_and_industry_categories'`.
Loses only tag metadata (and the project-to-tag links); no project, post or taxonomy term depends on it:

    DROP TABLE IF EXISTS "ProjectTag";
    DROP TABLE IF EXISTS "Tag";
    DELETE FROM "TaxonomyTerm" WHERE "kind" = 'SECTOR' AND "slug" = 'ROBOTICS';

The eleven `ProjectCategory` labels stay: PostgreSQL cannot drop an enum label, and no column uses the enum. Run `npm run seed:pilot:remove`
first if the pilot scenario was seeded (its `ProjectTag` rows go with the projects either way).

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
