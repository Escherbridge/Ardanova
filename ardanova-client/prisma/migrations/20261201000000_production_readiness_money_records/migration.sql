-- Money records for production readiness (track production-readiness_20261130, slice money-schema).
-- The one migration the money-durability slices share: cash-out in flight (G-01), disclosure
-- registry and acknowledgements (G-04), hold write-ahead (G-08), reversal state and raise
-- deadline (G-02, G-22), treasury receipt platform units, manual-entry key and reconcile attempt,
-- release-mandate attempts and acknowledgements (G-11), settlement send stamp, outbox value-key fingerprint (G-10), account-handoff attempts (G-20).
-- Column meanings: ardanova-backend-api-mcp/api-server/src/ArdaNova.Domain/Models/Entities/AGENTS.md,
-- "Money records".
--
-- Strictly additive. Existing rows: every new column on an existing table is NULL (no default,
-- no backfill, no table rewrite); new tables start empty; the two enum labels change no row.
-- Every statement is guarded, so a re-run after a partial manual apply creates nothing twice.
--
-- `ALTER TYPE ... ADD VALUE` (PostgreSQL 12+) is safe in this transaction only because nothing
-- below USES 'REVERSED'. Do not add a statement that writes or compares it here.
-- Generated with `prisma migrate diff`, then guarded by hand. Rollback: see the PR description.

-- SET LOCAL: Prisma sends this file as one implicit transaction, so the timeout ends with it
-- (verified: a probe migration read lock_timeout = 5s back inside the same file).
SET LOCAL lock_timeout = '5s';

-- Enums ------------------------------------------------------------------------------------------

DO $$ BEGIN
  CREATE TYPE "CashOutIntentState" AS ENUM ('PENDING', 'SUBMITTED', 'PAID', 'FAILED', 'VOIDED', 'REVERSED');
EXCEPTION WHEN duplicate_object THEN NULL;
END $$;

DO $$ BEGIN
  CREATE TYPE "HoldOpenIntentState" AS ENUM ('PENDING', 'ADOPTED', 'RELEASED', 'FAILED');
EXCEPTION WHEN duplicate_object THEN NULL;
END $$;

DO $$ BEGIN
  CREATE TYPE "ReleaseMandateAttemptState" AS ENUM ('PENDING', 'UNKNOWN', 'RELEASED', 'REFUSED', 'NEEDS_REVIEW');
EXCEPTION WHEN duplicate_object THEN NULL;
END $$;

DO $$ BEGIN
  CREATE TYPE "AccountHandoffAttemptState" AS ENUM ('REQUESTED', 'PENDING', 'APPROVING', 'APPROVED', 'DECLINED', 'EXPIRED');
EXCEPTION WHEN duplicate_object THEN NULL;
END $$;

ALTER TYPE "FundingIntentStatus" ADD VALUE IF NOT EXISTS 'REVERSED';

ALTER TYPE "PayoutStatus" ADD VALUE IF NOT EXISTS 'REVERSED';

-- Columns on existing tables (all nullable, no default: metadata-only) ---------------------------

ALTER TABLE "FundingIntent" ADD COLUMN IF NOT EXISTS "disclosureAcknowledgementId" TEXT,
ADD COLUMN IF NOT EXISTS "reversalReasonCode" TEXT,
ADD COLUMN IF NOT EXISTS "reversalReceiptReference" TEXT,
ADD COLUMN IF NOT EXISTS "reversalShortfallBaseUnits" BIGINT,
ADD COLUMN IF NOT EXISTS "reversedAt" TIMESTAMP(3);

ALTER TABLE "PayoutRequest" ADD COLUMN IF NOT EXISTS "reversalReasonCode" TEXT,
ADD COLUMN IF NOT EXISTS "reversalReceiptReference" TEXT,
ADD COLUMN IF NOT EXISTS "reversalShortfallMinorUnits" BIGINT,
ADD COLUMN IF NOT EXISTS "reversedAt" TIMESTAMP(3);

ALTER TABLE "PlatformTreasury" ADD COLUMN IF NOT EXISTS "lastReconcileAttemptAt" TIMESTAMP(3),
ADD COLUMN IF NOT EXISTS "lastReconcileOutcome" TEXT;

ALTER TABLE "PlatformTreasuryTransaction" ADD COLUMN IF NOT EXISTS "platformAmountBaseUnits" BIGINT,
ADD COLUMN IF NOT EXISTS "requestKey" TEXT;

ALTER TABLE "ProjectTokenConfig" ADD COLUMN IF NOT EXISTS "fundingDeadlineAt" TIMESTAMP(3);

ALTER TABLE "EconomicOutbox" ADD COLUMN IF NOT EXISTS "valueKeyFingerprint" VARCHAR(12);

ALTER TABLE "EconomicSettlement" ADD COLUMN IF NOT EXISTS "sendStartedAt" TIMESTAMP(3),
ADD COLUMN IF NOT EXISTS "valueKeyFingerprint" VARCHAR(12);

-- New tables -------------------------------------------------------------------------------------

CREATE TABLE IF NOT EXISTS "CashOutIntent" (
    "id" TEXT NOT NULL,
    "userId" TEXT NOT NULL,
    "avatarId" TEXT NOT NULL,
    "requestKey" TEXT NOT NULL,
    "amountMinorUnits" BIGINT NOT NULL,
    "currencyCode" TEXT NOT NULL,
    "state" "CashOutIntentState" NOT NULL DEFAULT 'PENDING',
    "nodeIntentId" TEXT,
    "nodeStatus" TEXT,
    "failureCode" TEXT,
    "lastCheckedAt" TIMESTAMP(3),
    "paidAt" TIMESTAMP(3),
    "reversedAt" TIMESTAMP(3),
    "reversalReasonCode" TEXT,
    "reversalReceiptReference" TEXT,
    "resolvedAt" TIMESTAMP(3),
    "createdAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,
    "updatedAt" TIMESTAMP(3) NOT NULL,

    CONSTRAINT "CashOutIntent_pkey" PRIMARY KEY ("id")
);

CREATE TABLE IF NOT EXISTS "DisclosureVersion" (
    "id" TEXT NOT NULL,
    "scope" TEXT NOT NULL,
    "version" TEXT NOT NULL,
    "textHash" TEXT NOT NULL,
    "body" TEXT NOT NULL,
    "publishedAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,
    "supersededAt" TIMESTAMP(3),
    "createdAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT "DisclosureVersion_pkey" PRIMARY KEY ("id")
);

CREATE TABLE IF NOT EXISTS "DisclosureAcknowledgement" (
    "id" TEXT NOT NULL,
    "userId" TEXT NOT NULL,
    "disclosureVersionId" TEXT NOT NULL,
    "contextKey" TEXT NOT NULL,
    "acceptedAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT "DisclosureAcknowledgement_pkey" PRIMARY KEY ("id")
);

CREATE TABLE IF NOT EXISTS "HoldOpenIntent" (
    "id" TEXT NOT NULL,
    "holdChain" TEXT NOT NULL,
    "holdId" TEXT NOT NULL,
    "purpose" TEXT NOT NULL,
    "assetId" TEXT NOT NULL,
    "amountBaseUnits" TEXT NOT NULL,
    "reservePartition" TEXT,
    "recipientAvatarId" TEXT,
    "recipientUserId" TEXT,
    "projectTokenConfigId" TEXT,
    "taskCommerceAgreementId" TEXT,
    "tokenAllocationId" TEXT,
    "state" "HoldOpenIntentState" NOT NULL DEFAULT 'PENDING',
    "nodeState" TEXT,
    "sweepAttemptCount" INTEGER NOT NULL DEFAULT 0,
    "lastSweptAt" TIMESTAMP(3),
    "nextSweepAt" TIMESTAMP(3),
    "failureCode" TEXT,
    "resolvedAt" TIMESTAMP(3),
    "createdAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,
    "updatedAt" TIMESTAMP(3) NOT NULL,

    CONSTRAINT "HoldOpenIntent_pkey" PRIMARY KEY ("id")
);

CREATE TABLE IF NOT EXISTS "ReleaseMandateAttempt" (
    "id" TEXT NOT NULL,
    "tokenAllocationId" TEXT NOT NULL,
    "holdId" TEXT NOT NULL,
    "windowKey" TEXT NOT NULL,
    "requestKey" TEXT NOT NULL,
    "state" "ReleaseMandateAttemptState" NOT NULL DEFAULT 'PENDING',
    "attemptCount" INTEGER NOT NULL DEFAULT 0,
    "nextAttemptAt" TIMESTAMP(3),
    "leaseUntil" TIMESTAMP(3),
    "nodeReceiptReference" TEXT,
    "mandateId" TEXT,
    "expiresAt" TIMESTAMP(3),
    "requestPayloadHash" TEXT,
    "failureCode" TEXT,
    "lastFailureMessage" TEXT,
    "createdAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,
    "updatedAt" TIMESTAMP(3) NOT NULL,

    CONSTRAINT "ReleaseMandateAttempt_pkey" PRIMARY KEY ("id")
);

CREATE TABLE IF NOT EXISTS "AccountHandoffAttempt" (
    "id" TEXT NOT NULL,
    "userId" TEXT NOT NULL,
    "requestId" TEXT NOT NULL,
    "state" "AccountHandoffAttemptState" NOT NULL DEFAULT 'REQUESTED',
    "expiresAt" TIMESTAMP(3),
    "previousAttemptId" TEXT,
    "lastCheckedAt" TIMESTAMP(3),
    "resolvedAt" TIMESTAMP(3),
    "createdAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,
    "updatedAt" TIMESTAMP(3) NOT NULL,

    CONSTRAINT "AccountHandoffAttempt_pkey" PRIMARY KEY ("id")
);

CREATE TABLE IF NOT EXISTS "ReleaseMandateAcknowledgement" (
    "id" TEXT NOT NULL,
    "tokenAllocationId" TEXT NOT NULL,
    "mandateId" TEXT NOT NULL,
    "acknowledgedByUserId" TEXT NOT NULL,
    "acknowledgedAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,
    "note" TEXT,

    CONSTRAINT "ReleaseMandateAcknowledgement_pkey" PRIMARY KEY ("id")
);

-- Indexes ----------------------------------------------------------------------------------------

CREATE UNIQUE INDEX IF NOT EXISTS "CashOutIntent_nodeIntentId_key" ON "CashOutIntent"("nodeIntentId");
CREATE INDEX IF NOT EXISTS "CashOutIntent_userId_state_idx" ON "CashOutIntent"("userId", "state");
CREATE UNIQUE INDEX IF NOT EXISTS "CashOutIntent_userId_requestKey_key" ON "CashOutIntent"("userId", "requestKey");

CREATE INDEX IF NOT EXISTS "DisclosureVersion_scope_supersededAt_idx" ON "DisclosureVersion"("scope", "supersededAt");
CREATE UNIQUE INDEX IF NOT EXISTS "DisclosureVersion_scope_version_key" ON "DisclosureVersion"("scope", "version");

CREATE INDEX IF NOT EXISTS "DisclosureAcknowledgement_disclosureVersionId_idx" ON "DisclosureAcknowledgement"("disclosureVersionId");
CREATE UNIQUE INDEX IF NOT EXISTS "DisclosureAcknowledgement_userId_disclosureVersionId_contex_key" ON "DisclosureAcknowledgement"("userId", "disclosureVersionId", "contextKey");

CREATE UNIQUE INDEX IF NOT EXISTS "HoldOpenIntent_holdId_key" ON "HoldOpenIntent"("holdId");
CREATE INDEX IF NOT EXISTS "HoldOpenIntent_state_createdAt_idx" ON "HoldOpenIntent"("state", "createdAt");
CREATE INDEX IF NOT EXISTS "HoldOpenIntent_taskCommerceAgreementId_idx" ON "HoldOpenIntent"("taskCommerceAgreementId");
CREATE INDEX IF NOT EXISTS "HoldOpenIntent_tokenAllocationId_idx" ON "HoldOpenIntent"("tokenAllocationId");
CREATE INDEX IF NOT EXISTS "HoldOpenIntent_state_nextSweepAt_idx" ON "HoldOpenIntent"("state", "nextSweepAt");
CREATE UNIQUE INDEX IF NOT EXISTS "CashOutIntent_reversalReceiptReference_key" ON "CashOutIntent"("reversalReceiptReference");

CREATE UNIQUE INDEX IF NOT EXISTS "ReleaseMandateAttempt_windowKey_key" ON "ReleaseMandateAttempt"("windowKey");
CREATE UNIQUE INDEX IF NOT EXISTS "ReleaseMandateAttempt_requestKey_key" ON "ReleaseMandateAttempt"("requestKey");
CREATE UNIQUE INDEX IF NOT EXISTS "ReleaseMandateAttempt_nodeReceiptReference_key" ON "ReleaseMandateAttempt"("nodeReceiptReference");
CREATE INDEX IF NOT EXISTS "ReleaseMandateAttempt_state_nextAttemptAt_idx" ON "ReleaseMandateAttempt"("state", "nextAttemptAt");
CREATE INDEX IF NOT EXISTS "ReleaseMandateAttempt_tokenAllocationId_idx" ON "ReleaseMandateAttempt"("tokenAllocationId");
CREATE UNIQUE INDEX IF NOT EXISTS "ReleaseMandateAttempt_mandateId_key" ON "ReleaseMandateAttempt"("mandateId");

CREATE UNIQUE INDEX IF NOT EXISTS "ReleaseMandateAcknowledgement_mandateId_key" ON "ReleaseMandateAcknowledgement"("mandateId");
CREATE INDEX IF NOT EXISTS "ReleaseMandateAcknowledgement_tokenAllocationId_idx" ON "ReleaseMandateAcknowledgement"("tokenAllocationId");

CREATE UNIQUE INDEX IF NOT EXISTS "AccountHandoffAttempt_requestId_key" ON "AccountHandoffAttempt"("requestId");
CREATE INDEX IF NOT EXISTS "AccountHandoffAttempt_userId_createdAt_idx" ON "AccountHandoffAttempt"("userId", "createdAt");

-- On existing tables: every indexed column was added above and is NULL on every row, so a unique
-- index cannot fail on existing data (PostgreSQL treats NULLs as distinct).
CREATE UNIQUE INDEX IF NOT EXISTS "FundingIntent_reversalReceiptReference_key" ON "FundingIntent"("reversalReceiptReference");
CREATE INDEX IF NOT EXISTS "FundingIntent_disclosureAcknowledgementId_idx" ON "FundingIntent"("disclosureAcknowledgementId");
CREATE UNIQUE INDEX IF NOT EXISTS "PayoutRequest_reversalReceiptReference_key" ON "PayoutRequest"("reversalReceiptReference");
CREATE UNIQUE INDEX IF NOT EXISTS "PlatformTreasuryTransaction_requestKey_key" ON "PlatformTreasuryTransaction"("requestKey");

-- Foreign keys -----------------------------------------------------------------------------------

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'FundingIntent_disclosureAcknowledgementId_fkey') THEN
    ALTER TABLE "FundingIntent" ADD CONSTRAINT "FundingIntent_disclosureAcknowledgementId_fkey" FOREIGN KEY ("disclosureAcknowledgementId") REFERENCES "DisclosureAcknowledgement"("id") ON DELETE RESTRICT ON UPDATE CASCADE;
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'CashOutIntent_userId_fkey') THEN
    ALTER TABLE "CashOutIntent" ADD CONSTRAINT "CashOutIntent_userId_fkey" FOREIGN KEY ("userId") REFERENCES "User"("id") ON DELETE RESTRICT ON UPDATE CASCADE;
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'DisclosureAcknowledgement_userId_fkey') THEN
    ALTER TABLE "DisclosureAcknowledgement" ADD CONSTRAINT "DisclosureAcknowledgement_userId_fkey" FOREIGN KEY ("userId") REFERENCES "User"("id") ON DELETE RESTRICT ON UPDATE CASCADE;
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'DisclosureAcknowledgement_disclosureVersionId_fkey') THEN
    ALTER TABLE "DisclosureAcknowledgement" ADD CONSTRAINT "DisclosureAcknowledgement_disclosureVersionId_fkey" FOREIGN KEY ("disclosureVersionId") REFERENCES "DisclosureVersion"("id") ON DELETE RESTRICT ON UPDATE CASCADE;
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'AccountHandoffAttempt_userId_fkey') THEN
    ALTER TABLE "AccountHandoffAttempt" ADD CONSTRAINT "AccountHandoffAttempt_userId_fkey" FOREIGN KEY ("userId") REFERENCES "User"("id") ON DELETE RESTRICT ON UPDATE CASCADE;
  END IF;
END $$;

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ReleaseMandateAcknowledgement_acknowledgedByUserId_fkey') THEN
    ALTER TABLE "ReleaseMandateAcknowledgement" ADD CONSTRAINT "ReleaseMandateAcknowledgement_acknowledgedByUserId_fkey" FOREIGN KEY ("acknowledgedByUserId") REFERENCES "User"("id") ON DELETE RESTRICT ON UPDATE CASCADE;
  END IF;
END $$;
