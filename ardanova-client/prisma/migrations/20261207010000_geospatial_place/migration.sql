-- Geospatial plane, expand step. Additive only: one new table, one new enum, and nullable or defaulted columns.
--   1. "Place": the shared place shape (label, lat/lng, locality/region/country, optional service radius).
--   2. "WorkMode" enum (REMOTE, ON_SITE, HYBRID).
--   3. "workMode" (NOT NULL DEFAULT 'REMOTE') and nullable "placeId" on Project, ProjectTask, Opportunity, Guild.
--   4. Nullable "placeId" on Event (its format stays isOnline + location).
--   5. Nullable "homePlaceId" (coarse home area) and "travelRadiusKm" on User.
--
-- Existing rows: every row keeps behaving as remote (default REMOTE, no place). A constant default is catalog-only
-- in PostgreSQL 11+, so there is no table rewrite. No backfill, no drop, rename or type change, no foreign key.
--
-- Locks: ACCESS EXCLUSIVE on each altered table for the catalog change only (lock_timeout below fails the file
-- instead of waiting behind a long transaction). The indexes are on columns that are NULL everywhere, so builds are instant.
--
-- Safe beside the running backend: its EF model does not map any of these columns yet, so its inserts take the defaults
-- and its reads never select them. Rollback of a successful apply: see prisma/migrations/README.md.

-- SET LOCAL: Prisma sends this file as one implicit transaction, so the timeout ends with it.
SET LOCAL lock_timeout = '5s';

DO $$ BEGIN
  CREATE TYPE "WorkMode" AS ENUM ('REMOTE', 'ON_SITE', 'HYBRID');
EXCEPTION WHEN duplicate_object THEN NULL;
END $$;

CREATE TABLE IF NOT EXISTS "Place" (
  "id" TEXT NOT NULL,
  "label" TEXT NOT NULL,
  "latitude" DOUBLE PRECISION NOT NULL,
  "longitude" DOUBLE PRECISION NOT NULL,
  "locality" TEXT,
  "region" TEXT,
  "country" TEXT,
  "countryCode" TEXT,
  "serviceRadiusKm" DOUBLE PRECISION,
  "isApproximate" BOOLEAN NOT NULL DEFAULT false,
  "source" TEXT NOT NULL DEFAULT 'manual',
  "createdAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,
  CONSTRAINT "Place_pkey" PRIMARY KEY ("id")
);
CREATE INDEX IF NOT EXISTS "Place_latitude_longitude_idx" ON "Place"("latitude", "longitude");

ALTER TABLE "Project"     ADD COLUMN IF NOT EXISTS "workMode" "WorkMode" NOT NULL DEFAULT 'REMOTE', ADD COLUMN IF NOT EXISTS "placeId" TEXT;
ALTER TABLE "ProjectTask" ADD COLUMN IF NOT EXISTS "workMode" "WorkMode" NOT NULL DEFAULT 'REMOTE', ADD COLUMN IF NOT EXISTS "placeId" TEXT;
ALTER TABLE "Opportunity" ADD COLUMN IF NOT EXISTS "workMode" "WorkMode" NOT NULL DEFAULT 'REMOTE', ADD COLUMN IF NOT EXISTS "placeId" TEXT;
ALTER TABLE "Guild"       ADD COLUMN IF NOT EXISTS "workMode" "WorkMode" NOT NULL DEFAULT 'REMOTE', ADD COLUMN IF NOT EXISTS "placeId" TEXT;
ALTER TABLE "Event"       ADD COLUMN IF NOT EXISTS "placeId" TEXT;
ALTER TABLE "User"        ADD COLUMN IF NOT EXISTS "homePlaceId" TEXT, ADD COLUMN IF NOT EXISTS "travelRadiusKm" INTEGER;

CREATE INDEX IF NOT EXISTS "Project_placeId_idx"     ON "Project"("placeId");
CREATE INDEX IF NOT EXISTS "ProjectTask_placeId_idx" ON "ProjectTask"("placeId");
CREATE INDEX IF NOT EXISTS "Opportunity_placeId_idx" ON "Opportunity"("placeId");
CREATE INDEX IF NOT EXISTS "Guild_placeId_idx"       ON "Guild"("placeId");
CREATE INDEX IF NOT EXISTS "Event_placeId_idx"       ON "Event"("placeId");
CREATE INDEX IF NOT EXISTS "User_homePlaceId_idx"    ON "User"("homePlaceId");
