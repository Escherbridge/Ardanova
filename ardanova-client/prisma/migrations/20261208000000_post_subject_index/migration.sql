-- Plain (non-unique) index on Post("subjectKind", "subjectId"), additive only.
--   Serves "the card of this object": list pages read the feed post behind each listed object (feed.social), and the
--   publish lane and projector look cards up the same way. Without it that is a sequential scan of "Post" per page view.
--
-- Deliberately NOT the owed partial unique index (one canonical card per object): that waits for the backfill, see README "Owed".
-- Locks: SHARE on "Post" while it builds (blocks writes only); "Post" is tiny in production. lock_timeout fails the file
-- instead of waiting behind a long transaction. At larger sizes build it by hand with CREATE INDEX CONCURRENTLY first and
-- let IF NOT EXISTS skip it. Safe beside the running backend: no column or mapping changes. Rollback: see README.

-- SET LOCAL: Prisma sends this file as one implicit transaction, so the timeout ends with it.
SET LOCAL lock_timeout = '5s';

CREATE INDEX IF NOT EXISTS "Post_subjectKind_subjectId_idx" ON "Post"("subjectKind", "subjectId");
