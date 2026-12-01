-- Tag metadata and the industry categories (pilot scenario).
-- Lands AFTER 20261204000000 (the feed lane's migration takes the earlier stamp; rebase onto it, do not renumber).
--
-- One migration, additive only: eleven ProjectCategory labels, two new tables, two CHECK constraints, seed rows.
-- No existing table gains a column, no value is renamed or dropped, and no existing row is touched.
--
-- 1. "ProjectCategory" labels: the ten legacy codes missed most PrimusNeo industries (construction, manufacturing, energy,
--    transport and logistics, public sector, robotics) and the sectors the pilot projects also use (water and sanitation,
--    research, housing, retail, food and drink). No column uses this enum (Project.categories is comma-separated TEXT, see
--    database-architecture.dbml), so the labels only widen the vocabulary the backend's ValidCategories names. This file adds
--    labels and never USES them, because ALTER TYPE ... ADD VALUE cannot be followed in the same transaction by a use of the value.
-- 2. "Tag": meaning for hashtags and project tags (label, kind, optional parent, sectorCode for an industry, colour token).
--    It is a NEW table beside "TaxonomyTerm" on purpose: the running backend reads every active TaxonomyTerm into the enum-typed
--    TaxonomyKind, so a new kind label there would break it, while the backend never reads "Tag". "kind" is TEXT with a CHECK, so a
--    later kind is a one-line CHECK change instead of an enum label. A tag is never a gate: unknown hashtags keep working.
-- 3. "ProjectTag": the join between a project and its reference tags, so a project can be grouped by industry with a plain join.
-- 4. Seed: 68 reference tags (10 INDUSTRY, 34 TOPIC, 14 SKILL, 10 IMPACT_AREA) with deterministic ids ('tag_<slug>'), and the
--    ROBOTICS sector term, both ON CONFLICT DO NOTHING so a re-run, or a term an operator already edited, is left alone.
--    The client mirrors the tag list in src/lib/taxonomy/tag-reference.ts; tag-reference.test.ts fails if the two drift.
--
-- Existing rows: untouched. Deploy order: nothing in the backend reads the new objects, so the client can migrate first with the
-- old backend still serving; the generated C# entities for Tag and ProjectTag are inert until a later change queries them.
-- Rollback of a successful apply: see prisma/migrations/README.md.

-- SET LOCAL: Prisma sends this file as one implicit transaction, so the timeout ends with it.
SET LOCAL lock_timeout = '5s';

ALTER TYPE "ProjectCategory" ADD VALUE IF NOT EXISTS 'CONSTRUCTION';
ALTER TYPE "ProjectCategory" ADD VALUE IF NOT EXISTS 'MANUFACTURING';
ALTER TYPE "ProjectCategory" ADD VALUE IF NOT EXISTS 'ENERGY';
ALTER TYPE "ProjectCategory" ADD VALUE IF NOT EXISTS 'TRANSPORT_LOGISTICS';
ALTER TYPE "ProjectCategory" ADD VALUE IF NOT EXISTS 'CIVIC';
ALTER TYPE "ProjectCategory" ADD VALUE IF NOT EXISTS 'ROBOTICS';
ALTER TYPE "ProjectCategory" ADD VALUE IF NOT EXISTS 'WATER_SANITATION';
ALTER TYPE "ProjectCategory" ADD VALUE IF NOT EXISTS 'RESEARCH';
ALTER TYPE "ProjectCategory" ADD VALUE IF NOT EXISTS 'HOUSING';
ALTER TYPE "ProjectCategory" ADD VALUE IF NOT EXISTS 'RETAIL';
ALTER TYPE "ProjectCategory" ADD VALUE IF NOT EXISTS 'FOOD_BEVERAGE';

CREATE TABLE IF NOT EXISTS "Tag" (
    "id" TEXT NOT NULL,
    "slug" TEXT NOT NULL,
    "label" TEXT NOT NULL,
    "kind" VARCHAR(16) NOT NULL,
    "description" TEXT,
    "parentId" TEXT,
    "sectorCode" TEXT,
    "colorToken" VARCHAR(24),
    "sortOrder" INTEGER NOT NULL DEFAULT 0,
    "isActive" BOOLEAN NOT NULL DEFAULT true,
    "createdAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,
    "updatedAt" TIMESTAMP(3) NOT NULL,

    CONSTRAINT "Tag_pkey" PRIMARY KEY ("id")
);

CREATE UNIQUE INDEX IF NOT EXISTS "Tag_slug_key" ON "Tag"("slug");
CREATE INDEX IF NOT EXISTS "Tag_kind_sortOrder_idx" ON "Tag"("kind", "sortOrder");

-- The two CHECK constraints are raw-SQL-only (Prisma cannot model them); listed in prisma/migrations/README.md.
DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'Tag_kind_check') THEN
    ALTER TABLE "Tag" ADD CONSTRAINT "Tag_kind_check"
      CHECK ("kind" IN ('INDUSTRY', 'SKILL', 'TOPIC', 'IMPACT_AREA'));
  END IF;
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'Tag_colorToken_check') THEN
    ALTER TABLE "Tag" ADD CONSTRAINT "Tag_colorToken_check"
      CHECK ("colorToken" IS NULL OR "colorToken" IN
        ('primary', 'system', 'success', 'warning', 'accent', 'muted', 'neon-cyan', 'neon-green', 'neon-yellow', 'neon-purple'));
  END IF;
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'Tag_parentId_fkey') THEN
    ALTER TABLE "Tag" ADD CONSTRAINT "Tag_parentId_fkey"
      FOREIGN KEY ("parentId") REFERENCES "Tag"("id") ON DELETE SET NULL ON UPDATE CASCADE;
  END IF;
END $$;

CREATE TABLE IF NOT EXISTS "ProjectTag" (
    "id" TEXT NOT NULL,
    "projectId" TEXT NOT NULL,
    "tagId" TEXT NOT NULL,
    "createdAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT "ProjectTag_pkey" PRIMARY KEY ("id")
);

CREATE UNIQUE INDEX IF NOT EXISTS "ProjectTag_projectId_tagId_key" ON "ProjectTag"("projectId", "tagId");
CREATE INDEX IF NOT EXISTS "ProjectTag_tagId_idx" ON "ProjectTag"("tagId");

DO $$ BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ProjectTag_projectId_fkey') THEN
    ALTER TABLE "ProjectTag" ADD CONSTRAINT "ProjectTag_projectId_fkey"
      FOREIGN KEY ("projectId") REFERENCES "Project"("id") ON DELETE CASCADE ON UPDATE CASCADE;
  END IF;
  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ProjectTag_tagId_fkey') THEN
    ALTER TABLE "ProjectTag" ADD CONSTRAINT "ProjectTag_tagId_fkey"
      FOREIGN KEY ("tagId") REFERENCES "Tag"("id") ON DELETE CASCADE ON UPDATE CASCADE;
  END IF;
END $$;

-- Reference tags. A parent is named by slug and resolved to the deterministic id; the self foreign key is checked at the end of
-- the statement, so parents and children can be inserted together.
INSERT INTO "Tag" ("id", "slug", "label", "kind", "description", "parentId", "sectorCode", "colorToken", "sortOrder", "updatedAt")
SELECT 'tag_' || tag.slug, tag.slug, tag.label, tag.kind, tag.description,
       CASE WHEN tag.parent_slug IS NULL THEN NULL ELSE 'tag_' || tag.parent_slug END,
       tag.sector_code, tag.color_token, tag.sort_order, CURRENT_TIMESTAMP
FROM (VALUES
  ('construction', 'Construction and built environment', 'INDUSTRY', 'Building, renovating and maintaining structures, from one-room repairs to site-wide programs.', NULL, 'CONSTRUCTION', 'warning', 10),
  ('manufacturing', 'Manufacturing and industrial production', 'INDUSTRY', 'Making and assembling goods, from one-off parts to repeat batches.', NULL, 'MANUFACTURING', 'system', 20),
  ('agriculture-food', 'Agriculture and food systems', 'INDUSTRY', 'Growing, handling and selling plants and food, and the land they depend on.', NULL, 'AGRICULTURE', 'success', 30),
  ('robotics', 'Robotics and autonomous systems', 'INDUSTRY', 'Machines that sense, move and decide in shared physical space.', NULL, 'ROBOTICS', 'neon-purple', 40),
  ('energy-utilities', 'Energy and utilities', 'INDUSTRY', 'Producing, storing, saving and distributing power, heat and water.', NULL, 'ENERGY', 'neon-yellow', 50),
  ('public-sector', 'Governance and public sector', 'INDUSTRY', 'Local government, public records, public land and civic participation.', NULL, 'CIVIC', 'accent', 60),
  ('finance', 'Finance and investing', 'INDUSTRY', 'Record keeping, shared ownership and money handling for small organizations.', NULL, 'FINANCE', 'neon-green', 70),
  ('software', 'Technology and software', 'INDUSTRY', 'Software, developer tools and the practices of teams that build them.', NULL, 'TECHNOLOGY', 'neon-cyan', 80),
  ('health-life-sciences', 'Healthcare and life sciences', 'INDUSTRY', 'Care delivery, patient experience, laboratories and health research.', NULL, 'HEALTHCARE', 'primary', 90),
  ('logistics-mobility', 'Logistics and mobility', 'INDUSTRY', 'Moving people and goods, and the handoffs in between.', NULL, 'TRANSPORT_LOGISTICS', 'muted', 100),
  ('plant-data', 'Plant data', 'TOPIC', 'Regional records of which plants grow where, and how well.', 'agriculture-food', NULL, 'success', 110),
  ('marketplace', 'Marketplace', 'TOPIC', 'Listing, finding and buying from independent sellers.', 'agriculture-food', NULL, 'success', 120),
  ('provenance', 'Provenance and traceability', 'TOPIC', 'Knowing where a plant, batch or part came from and who handled it.', 'agriculture-food', NULL, 'success', 130),
  ('post-harvest', 'Post-harvest handling', 'TOPIC', 'Storage, grading and cooling between field and buyer.', 'agriculture-food', NULL, 'success', 140),
  ('geospatial', 'Geospatial mapping', 'TOPIC', 'Maps, layers and location data tied to real places.', 'software', NULL, 'neon-cyan', 150),
  ('offline-first', 'Offline-first', 'TOPIC', 'Works with no signal and syncs when a connection returns.', 'software', NULL, 'neon-cyan', 160),
  ('open-source', 'Open source', 'TOPIC', 'Code and specifications published for anyone to use and improve.', 'software', NULL, 'neon-cyan', 170),
  ('contribution-records', 'Contribution records', 'TOPIC', 'A fair, checkable record of who contributed what.', 'software', NULL, 'neon-cyan', 180),
  ('decision-records', 'Decision records', 'TOPIC', 'Writing down what was decided, by whom and why.', 'software', NULL, 'neon-cyan', 190),
  ('land-restoration', 'Land restoration', 'TOPIC', 'Returning degraded land to healthy native cover.', 'public-sector', NULL, 'accent', 200),
  ('open-records', 'Open records', 'TOPIC', 'Public documents that people can search and read.', 'public-sector', NULL, 'accent', 210),
  ('participatory-budgeting', 'Participatory budgeting', 'TOPIC', 'Residents decide how a share of a public budget is spent.', 'public-sector', NULL, 'accent', 220),
  ('site-records', 'Site records', 'TOPIC', 'Daily logs, photos and punch lists from the job site.', 'construction', NULL, 'warning', 230),
  ('salvage-reuse', 'Salvage and reuse', 'TOPIC', 'Keeping usable materials out of the skip.', 'construction', NULL, 'warning', 240),
  ('permitting', 'Permitting', 'TOPIC', 'Preparing and tracking applications to the building authority.', 'construction', NULL, 'warning', 250),
  ('shared-tooling', 'Shared tooling', 'TOPIC', 'Fixtures, dies and machines used by more than one shop.', 'manufacturing', NULL, 'system', 260),
  ('condition-monitoring', 'Condition monitoring', 'TOPIC', 'Watching machine health to service before it fails.', 'manufacturing', NULL, 'system', 270),
  ('batch-traceability', 'Batch traceability', 'TOPIC', 'Linking every finished batch to its inputs and steps.', 'manufacturing', NULL, 'system', 280),
  ('fleet-coordination', 'Fleet coordination', 'TOPIC', 'Many machines from different makers sharing one floor.', 'robotics', NULL, 'neon-purple', 290),
  ('inspection', 'Inspection', 'TOPIC', 'Looking inside places people cannot easily reach.', 'robotics', NULL, 'neon-purple', 300),
  ('greenhouse-automation', 'Greenhouse automation', 'TOPIC', 'Machines that move, tend and count plants under cover.', 'robotics', NULL, 'neon-purple', 310),
  ('community-energy', 'Community energy', 'TOPIC', 'Power equipment owned and run by the people who use it.', 'energy-utilities', NULL, 'neon-yellow', 320),
  ('heat-pumps', 'Heat pumps', 'TOPIC', 'Efficient electric heating and cooling for homes.', 'energy-utilities', NULL, 'neon-yellow', 330),
  ('resilience', 'Resilience', 'TOPIC', 'Keeping essential services running through outages and storms.', 'energy-utilities', NULL, 'neon-yellow', 340),
  ('cooperative-finance', 'Cooperative finance', 'TOPIC', 'Records and rules for organizations their members own.', 'finance', NULL, 'neon-green', 350),
  ('bookkeeping', 'Bookkeeping', 'TOPIC', 'Keeping honest books for a small business.', 'finance', NULL, 'neon-green', 360),
  ('savings-circles', 'Savings circles', 'TOPIC', 'Groups that pool and take turns receiving their own savings.', 'finance', NULL, 'neon-green', 370),
  ('co-design', 'Co-design', 'TOPIC', 'Designing with the people affected, not for them.', 'health-life-sciences', NULL, 'primary', 380),
  ('care-coordination', 'Care coordination', 'TOPIC', 'Making sure a referral or plan reaches the next provider.', 'health-life-sciences', NULL, 'primary', 390),
  ('lab-operations', 'Lab operations', 'TOPIC', 'Samples, labels, freezers and the paperwork around them.', 'health-life-sciences', NULL, 'primary', 400),
  ('last-mile', 'Last mile', 'TOPIC', 'The final leg from a hub to a doorstep or pickup point.', 'logistics-mobility', NULL, 'muted', 410),
  ('shared-rides', 'Shared rides', 'TOPIC', 'Neighbors and volunteers moving other neighbors.', 'logistics-mobility', NULL, 'muted', 420),
  ('reuse-logistics', 'Reuse logistics', 'TOPIC', 'Getting reusable crates, pallets and containers back into use.', 'logistics-mobility', NULL, 'muted', 430),
  ('pilot-demo', 'Pilot demo data', 'TOPIC', 'Marks sample projects and people from the pilot demo scenario.', NULL, NULL, 'muted', 440),
  ('gis', 'GIS', 'SKILL', 'Working with spatial data, layers and map tooling.', NULL, NULL, 'muted', 450),
  ('backend-engineering', 'Backend engineering', 'SKILL', 'Services, databases and APIs.', NULL, NULL, 'muted', 460),
  ('mobile-development', 'Mobile development', 'SKILL', 'Phone and tablet apps, including offline use.', NULL, NULL, 'muted', 470),
  ('data-engineering', 'Data engineering', 'SKILL', 'Pipelines, cleaning and storage of large datasets.', NULL, NULL, 'muted', 480),
  ('embedded-systems', 'Embedded systems', 'SKILL', 'Firmware and electronics for small devices.', NULL, NULL, 'muted', 490),
  ('mechanical-design', 'Mechanical design', 'SKILL', 'Parts, assemblies and how they are made.', NULL, NULL, 'muted', 500),
  ('ux-research', 'UX research', 'SKILL', 'Learning how people actually do the work.', NULL, NULL, 'muted', 510),
  ('community-organizing', 'Community organizing', 'SKILL', 'Bringing groups of people together around a shared aim.', NULL, NULL, 'muted', 520),
  ('grant-writing', 'Grant writing', 'SKILL', 'Funding applications and reporting.', NULL, NULL, 'muted', 530),
  ('supply-chain', 'Supply chain', 'SKILL', 'Sourcing, inventory and movement of goods.', NULL, NULL, 'muted', 540),
  ('electrical', 'Electrical work', 'SKILL', 'Wiring, panels and power equipment.', NULL, NULL, 'muted', 550),
  ('horticulture', 'Horticulture', 'SKILL', 'Growing and caring for plants, from seed to sale.', NULL, NULL, 'muted', 560),
  ('machine-learning', 'Machine learning', 'SKILL', 'Models trained on examples, and checking they work.', NULL, NULL, 'muted', 570),
  ('accounting', 'Accounting', 'SKILL', 'Books, reporting and compliance.', NULL, NULL, 'muted', 580),
  ('climate-resilience', 'Climate resilience', 'IMPACT_AREA', 'Helping places and people cope with heat, storms and drought.', NULL, NULL, 'success', 590),
  ('food-security', 'Food security', 'IMPACT_AREA', 'Reliable access to good food.', NULL, NULL, 'warning', 600),
  ('health-access', 'Health access', 'IMPACT_AREA', 'Getting care to people who struggle to reach it.', NULL, NULL, 'primary', 610),
  ('local-economy', 'Local economy', 'IMPACT_AREA', 'Money and work that stay in the community.', NULL, NULL, 'neon-green', 620),
  ('public-trust', 'Public trust', 'IMPACT_AREA', 'People being able to check what their institutions did.', NULL, NULL, 'accent', 630),
  ('waste-reduction', 'Waste reduction', 'IMPACT_AREA', 'Less thrown away, more reused.', NULL, NULL, 'system', 640),
  ('workforce', 'Workforce', 'IMPACT_AREA', 'Skills, training and fair work for the people doing the job.', NULL, NULL, 'neon-cyan', 650),
  ('biodiversity', 'Biodiversity', 'IMPACT_AREA', 'Keeping a wide variety of native plants and animals.', NULL, NULL, 'success', 660),
  ('safety', 'Safety', 'IMPACT_AREA', 'Fewer injuries and fewer near misses.', NULL, NULL, 'primary', 670),
  ('affordability', 'Affordability', 'IMPACT_AREA', 'Bringing costs within reach.', NULL, NULL, 'neon-yellow', 680)
) AS tag(slug, label, kind, description, parent_slug, sector_code, color_token, sort_order)
ON CONFLICT ("slug") DO NOTHING;

-- ROBOTICS joins the SECTOR vocabulary (SECTOR is an existing label, so using it here is fine). Mirrored in src/lib/taxonomy/labels.ts.
INSERT INTO "TaxonomyTerm" ("id", "kind", "slug", "label", "description", "sortOrder", "updatedAt")
VALUES ('taxonomy_sector_robotics', 'SECTOR'::"TaxonomyKind", 'ROBOTICS', 'Robotics', 'Machines that sense, move and decide in shared physical space', 175, CURRENT_TIMESTAMP)
ON CONFLICT ("kind", "slug") DO NOTHING;
