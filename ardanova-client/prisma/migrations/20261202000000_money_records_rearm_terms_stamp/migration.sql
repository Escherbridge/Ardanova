-- Money records, second expand step (track production-readiness_20261130, slice money-schema-2).
-- Four owed pieces, schema only (nothing reads or writes any of it until the follow-up backend PR):
--   1. ReleaseMandateRearmEvent: append-only audit of every release-mandate re-arm, refused and repeated ones included.
--   2. ReleaseTermsAcknowledgement: a member's agreement to a hold's release terms, made before any mandate exists.
--   3. PayoutRequest.valueKeyFingerprint and sendStartedAt: the value-key stamp EconomicSettlement already has.
--   4. CashOutIntent: one open intent per member enforced by a partial unique index, and an attempt counter.
-- Column meanings: ardanova-backend-api-mcp/api-server/src/ArdaNova.Application/Services/Implementations/AGENTS.md
-- (Release mandates; Cash-out intent) and prisma/migrations/README.md.
--
-- Strictly additive. Existing rows: every new column on an existing table is NULL, except
-- CashOutIntent.attemptCount, which reads 0 through a constant default (metadata-only on PostgreSQL 11+, no rewrite).
-- New tables start empty. No enum label is added: the partial index below is written so it needs none.
-- Every statement is guarded, so a re-run after a partial manual apply creates nothing twice.
--
-- Locks (all brief: the money tables are empty or tiny, and lock_timeout below fails the file instead of waiting):
--   ALTER TABLE ... ADD COLUMN        ACCESS EXCLUSIVE on "CashOutIntent" / "PayoutRequest"; catalog-only, no scan, no rewrite.
--   CREATE TABLE / new-table indexes  lock only the new, unreferenced table.
--   ADD CONSTRAINT ... FOREIGN KEY    SHARE ROW EXCLUSIVE on "User" and "DisclosureVersion" (writes wait a moment) and on
--                                     the new table; validation scans only the empty new table.
--   CREATE UNIQUE INDEX (partial)     SHARE on "CashOutIntent" while it builds (writes wait, reads do not); the build scans
--                                     the table, which is empty in production. Not CONCURRENTLY: Prisma runs this file in one transaction.
--
-- Safe beside the running backend: it knows none of these objects, and its inserts into "CashOutIntent"
-- omit the new column so the default applies.
-- Generated with `prisma migrate diff`, then guarded by hand. Rollback: see the PR description.

-- SET LOCAL: Prisma sends this file as one implicit transaction, so the timeout ends with it.
SET LOCAL lock_timeout = '5s';

-- Columns on existing tables ---------------------------------------------------------------------

ALTER TABLE "PayoutRequest" ADD COLUMN IF NOT EXISTS "sendStartedAt" TIMESTAMP(3),
ADD COLUMN IF NOT EXISTS "valueKeyFingerprint" VARCHAR(12);

ALTER TABLE "CashOutIntent" ADD COLUMN IF NOT EXISTS "attemptCount" INTEGER NOT NULL DEFAULT 0;

-- New tables -------------------------------------------------------------------------------------

CREATE TABLE IF NOT EXISTS "ReleaseMandateRearmEvent" (
    "id" TEXT NOT NULL,
    "tokenAllocationId" TEXT NOT NULL,
    "holdId" TEXT,
    "actorUserId" TEXT,
    "reason" TEXT,
    "mandateIdsJson" TEXT NOT NULL DEFAULT '[]',
    "outcome" TEXT NOT NULL,
    "refusalCode" TEXT,
    "createdAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT "ReleaseMandateRearmEvent_pkey" PRIMARY KEY ("id")
);

CREATE TABLE IF NOT EXISTS "ReleaseTermsAcknowledgement" (
    "id" TEXT NOT NULL,
    "userId" TEXT NOT NULL,
    "tokenAllocationId" TEXT NOT NULL,
    "holdId" TEXT NOT NULL,
    "holdVersion" BIGINT NOT NULL,
    "definitionHash" TEXT NOT NULL,
    "disclosureVersionId" TEXT NOT NULL,
    "acknowledgedAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT "ReleaseTermsAcknowledgement_pkey" PRIMARY KEY ("id")
);

-- Indexes ----------------------------------------------------------------------------------------

-- Serves "re-arms for this allocation and window in the last 24 hours". Deliberately not unique: repeats are the point.
CREATE INDEX IF NOT EXISTS "ReleaseMandateRearmEvent_tokenAllocationId_holdId_createdAt_idx" ON "ReleaseMandateRearmEvent"("tokenAllocationId", "holdId", "createdAt");

CREATE INDEX IF NOT EXISTS "ReleaseTermsAcknowledgement_tokenAllocationId_idx" ON "ReleaseTermsAcknowledgement"("tokenAllocationId");
CREATE INDEX IF NOT EXISTS "ReleaseTermsAcknowledgement_disclosureVersionId_idx" ON "ReleaseTermsAcknowledgement"("disclosureVersionId");
CREATE UNIQUE INDEX IF NOT EXISTS "ReleaseTermsAcknowledgement_userId_holdId_definitionHash_key" ON "ReleaseTermsAcknowledgement"("userId", "holdId", "definitionHash");

-- RAW SQL ONLY: Prisma has no partial-index model, so schema.prisma and the DBML cannot name this index and
-- `prisma migrate diff` ignores it (proof in prisma/migrations/README.md). One open cash-out per member, enforced by the
-- database. "Open" is written as NOT terminal (not PENDING/SUBMITTED) so a later NEEDS_REVIEW label is open without
-- touching the index, and the predicate never names a label added in this transaction.
DO $$ BEGIN
  IF EXISTS (
    SELECT 1 FROM "CashOutIntent"
    WHERE "state" NOT IN ('PAID', 'FAILED', 'VOIDED', 'REVERSED')
    GROUP BY "userId" HAVING count(*) > 1
  ) THEN
    RAISE EXCEPTION 'CashOutIntent has a member with more than one open intent; resolve it before this migration';
  END IF;
END $$;

CREATE UNIQUE INDEX IF NOT EXISTS "CashOutIntent_userId_open_key" ON "CashOutIntent"("userId")
  WHERE "state" NOT IN ('PAID', 'FAILED', 'VOIDED', 'REVERSED');

-- Foreign keys -----------------------------------------------------------------------------------

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ReleaseMandateRearmEvent_actorUserId_fkey') THEN
    ALTER TABLE "ReleaseMandateRearmEvent" ADD CONSTRAINT "ReleaseMandateRearmEvent_actorUserId_fkey" FOREIGN KEY ("actorUserId") REFERENCES "User"("id") ON DELETE RESTRICT ON UPDATE CASCADE;
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ReleaseTermsAcknowledgement_userId_fkey') THEN
    ALTER TABLE "ReleaseTermsAcknowledgement" ADD CONSTRAINT "ReleaseTermsAcknowledgement_userId_fkey" FOREIGN KEY ("userId") REFERENCES "User"("id") ON DELETE RESTRICT ON UPDATE CASCADE;
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ReleaseTermsAcknowledgement_disclosureVersionId_fkey') THEN
    ALTER TABLE "ReleaseTermsAcknowledgement" ADD CONSTRAINT "ReleaseTermsAcknowledgement_disclosureVersionId_fkey" FOREIGN KEY ("disclosureVersionId") REFERENCES "DisclosureVersion"("id") ON DELETE RESTRICT ON UPDATE CASCADE;
  END IF;
END $$;
