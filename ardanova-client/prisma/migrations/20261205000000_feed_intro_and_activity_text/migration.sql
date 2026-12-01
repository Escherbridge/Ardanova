-- Feed intro prompt and activity text, expand step (two nullable columns, nothing else).
-- Schema only: nothing reads or writes either column until the follow-up backend PR (EF mapping) and the feed UI.
--   1. "User"."introDismissedAt": when the member dismissed the "introduce yourself" prompt. NULL = not dismissed.
--   2. "FeedActivity"."text": the author's words on a SHARED / INTRODUCED activity (today they are squeezed into "state").
--
-- Existing rows: untouched. Both columns are nullable with no default, so this is a catalog-only change: no rewrite, no scan,
-- no NOT NULL, no index, no data change. No drop, rename or type change on an existing column.
--
-- Locks: ACCESS EXCLUSIVE on "User" and "FeedActivity" for the catalog change only (lock_timeout below fails the file instead of
-- waiting behind a long transaction).
--
-- Safe beside the running backend: its EF model maps neither column, so its inserts omit them (NULL) and its reads never select them.
-- Rollback of a successful apply: see prisma/migrations/README.md.

-- SET LOCAL: Prisma sends this file as one implicit transaction, so the timeout ends with it.
SET LOCAL lock_timeout = '5s';

ALTER TABLE "User" ADD COLUMN IF NOT EXISTS "introDismissedAt" TIMESTAMP(3);

ALTER TABLE "FeedActivity" ADD COLUMN IF NOT EXISTS "text" TEXT;
