-- Unified feed, expand step S0 (every card references a subject object; state changes fold into the card as activity).
-- Schema only: nothing reads or writes any of it until the follow-up backend PR (EF model) and the backfill.
--   1. Enum "FeedSubjectKind".
--   2. Six columns on "Post": subjectKind, subjectId, lastActivityAt, activityState, snapshot (all NULL) and activityCount (constant default 0).
--   3. Table "FeedActivity": one row per state change folded into a card. sourceKey = {kind}:{id}:{state}, unique, so projector writes are idempotent.
--   4. Raw-SQL-only partial index for the new ranking scan: "Post_lastActivityAt_id_live_idx" (see prisma/migrations/README.md).
-- NOT here, on purpose: the partial unique index ("subjectKind","subjectId") WHERE "subjectKind" <> 'NOTE'. Existing rows hold several cards per
-- object and the backfill that picks one canonical card has not run, so a constraint the running code could violate is not an expand step.
-- It is owed after the backfill and the projector change (README, Owed).
--
-- Existing rows: untouched. Every new "Post" column is NULL except activityCount, which reads 0 through a constant default
-- (metadata-only on PostgreSQL 11+, no rewrite). No drop, rename, type change, NOT NULL on an existing column, or data change.
-- Every statement is guarded, so a re-run after a partial manual apply creates nothing twice.
--
-- Locks (lock_timeout below fails the file instead of waiting; "Post" has about 21 rows in production):
--   CREATE TYPE                        none on existing tables.
--   ALTER TABLE "Post" ADD COLUMN x6   ACCESS EXCLUSIVE on "Post"; catalog-only, no scan, no rewrite.
--   CREATE TABLE "FeedActivity" + its indexes   lock only the new, unreferenced table.
--   ADD CONSTRAINT ... FOREIGN KEY     SHARE ROW EXCLUSIVE on "Post" and on "User" (writes wait a moment) and on the new table;
--                                      validation scans only the empty new table.
--   CREATE INDEX (plain)               SHARE on "Post": writes wait while it builds (instant at this size). CONCURRENTLY cannot run
--                                      inside Prisma's transaction; at larger sizes rebuild it out of band (README).
--
-- Safe beside the running backend: its EF model maps none of the new columns, so its inserts omit them (defaults apply) and its
-- reads never select them. Deleting a "Post" (the projector's sweep) cascades to its FeedActivity rows.
-- Generated with `prisma migrate diff`, then guarded by hand. Rollback of a successful apply: see the README.

-- SET LOCAL: Prisma sends this file as one implicit transaction, so the timeout ends with it.
SET LOCAL lock_timeout = '5s';

-- Enum -------------------------------------------------------------------------------------------

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_type WHERE typname = 'FeedSubjectKind') THEN
    CREATE TYPE "FeedSubjectKind" AS ENUM ('NOTE', 'PROJECT', 'TASK', 'OPPORTUNITY', 'EVENT', 'GUILD', 'PROPOSAL', 'PRODUCT', 'MEMBER');
  END IF;
END $$;

-- Columns on "Post" ------------------------------------------------------------------------------

ALTER TABLE "Post" ADD COLUMN IF NOT EXISTS "subjectKind" "FeedSubjectKind",
ADD COLUMN IF NOT EXISTS "subjectId" TEXT,
ADD COLUMN IF NOT EXISTS "lastActivityAt" TIMESTAMP(3),
ADD COLUMN IF NOT EXISTS "activityState" TEXT,
ADD COLUMN IF NOT EXISTS "activityCount" INTEGER NOT NULL DEFAULT 0,
ADD COLUMN IF NOT EXISTS "snapshot" JSONB;

-- New table --------------------------------------------------------------------------------------

CREATE TABLE IF NOT EXISTS "FeedActivity" (
    "id" TEXT NOT NULL,
    "postId" TEXT NOT NULL,
    "kind" TEXT NOT NULL,
    "state" TEXT,
    "actorId" TEXT,
    "occurredAt" TIMESTAMP(3) NOT NULL,
    "sourceKey" TEXT NOT NULL,
    "createdAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT "FeedActivity_pkey" PRIMARY KEY ("id")
);

-- Indexes ----------------------------------------------------------------------------------------

CREATE UNIQUE INDEX IF NOT EXISTS "FeedActivity_sourceKey_key" ON "FeedActivity"("sourceKey");
CREATE INDEX IF NOT EXISTS "FeedActivity_postId_occurredAt_idx" ON "FeedActivity"("postId", "occurredAt");

-- Raw-SQL-only (Prisma cannot express a partial index; `migrate diff` ignores it). Serves the keyset scan (lastActivityAt DESC, id DESC) over live cards.
CREATE INDEX IF NOT EXISTS "Post_lastActivityAt_id_live_idx" ON "Post" ("lastActivityAt" DESC, "id" DESC) WHERE "retractedAt" IS NULL;

-- Foreign keys -----------------------------------------------------------------------------------

-- CASCADE: a card's history goes with the card. The projector's sweep hard-deletes a Post whose source is gone (FeedEnvelopeStore.RemoveAsync).
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'FeedActivity_postId_fkey') THEN
    ALTER TABLE "FeedActivity" ADD CONSTRAINT "FeedActivity_postId_fkey" FOREIGN KEY ("postId") REFERENCES "Post"("id") ON DELETE CASCADE ON UPDATE CASCADE;
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'FeedActivity_actorId_fkey') THEN
    ALTER TABLE "FeedActivity" ADD CONSTRAINT "FeedActivity_actorId_fkey" FOREIGN KEY ("actorId") REFERENCES "User"("id") ON DELETE SET NULL ON UPDATE CASCADE;
  END IF;
END $$;
