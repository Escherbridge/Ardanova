-- AZOA verification status cache age, expand step (one nullable column, nothing else).
--   1. "User"."azoaStatusCheckedAt": when ArdaNova last read this member's verification status from AZOA. NULL = never read.
--
-- Existing rows: untouched. The column is nullable with no default, so this is a catalog-only change: no rewrite, no scan,
-- no NOT NULL, no index, no data change. No drop, rename or type change on an existing column.
--
-- Locks: ACCESS EXCLUSIVE on "User" for the catalog change only (lock_timeout below fails the file instead of
-- waiting behind a long transaction).
--
-- Safe beside the running backend: its EF model does not map the column yet, so its inserts omit it (NULL) and its reads never select it.
-- Rollback of a successful apply: see prisma/migrations/README.md.

-- SET LOCAL: Prisma sends this file as one implicit transaction, so the timeout ends with it.
SET LOCAL lock_timeout = '5s';

ALTER TABLE "User" ADD COLUMN IF NOT EXISTS "azoaStatusCheckedAt" TIMESTAMP(3);
