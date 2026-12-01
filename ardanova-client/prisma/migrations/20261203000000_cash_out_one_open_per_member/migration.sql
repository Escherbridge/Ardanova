-- One open cash-out per member (track production-readiness_20261130, slice open-cashout-index).
-- Adds ONE raw-SQL partial unique index. Prisma cannot model it: it is absent from schema.prisma and `prisma migrate diff` ignores it
-- (see prisma/migrations/README.md, "Raw-SQL-only objects"). No column, table, enum label or row is added, changed or removed.
--
-- "Open" is every state that is not terminal, so a state added later counts as open by default.
-- Why it is safe now: the backend admits a cash-out and reopens a refused one under a per-member advisory lock, and a reopen that would
-- create a second open intent stays FAILED with failureCode NEEDS_REVIEW (outside this index). See
-- ardanova-backend-api-mcp/api-server/src/ArdaNova.Application/Services/Implementations/AGENTS.md, "Cash-out intent".
--
-- Existing rows: untouched. The guard below fails the whole file with a readable message if any member already has two open intents.
-- Lock: CREATE UNIQUE INDEX (not CONCURRENTLY, which cannot run inside Prisma's transaction) takes SHARE on "CashOutIntent", so writes
-- wait while it builds. The table is empty in production, so that is instant; at larger sizes it would block cash-out writes briefly.
-- lock_timeout makes the file fail rather than queue behind a long transaction.
-- Rollback of a successful apply: see the README.

-- SET LOCAL: Prisma sends this file as one implicit transaction, so the timeout ends with it.
SET LOCAL lock_timeout = '5s';

DO $$
DECLARE
  offenders TEXT;
BEGIN
  SELECT string_agg("userId" || ' (' || open_count || ')', ', ' ORDER BY "userId") INTO offenders
  FROM (
    SELECT "userId", count(*) AS open_count
    FROM "CashOutIntent"
    WHERE state NOT IN ('PAID', 'FAILED', 'VOIDED', 'REVERSED')
    GROUP BY "userId"
    HAVING count(*) > 1
  ) AS members;

  IF offenders IS NOT NULL THEN
    RAISE EXCEPTION 'Cannot add CashOutIntent_userId_open_key: members with more than one non-terminal cash-out intent (userId (count)): %. Resolve them (void or settle the extra intents) and redeploy.', offenders;
  END IF;
END $$;

CREATE UNIQUE INDEX IF NOT EXISTS "CashOutIntent_userId_open_key" ON "CashOutIntent" ("userId") WHERE state NOT IN ('PAID', 'FAILED', 'VOIDED', 'REVERSED');
