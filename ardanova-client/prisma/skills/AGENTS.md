# Skill taxonomy (seed data)

A three-tier tree, `SkillNode`: CATEGORY > SPECIALTY > SKILL. Seeded breadth matches freelance marketplaces
(web/mobile dev, IT, AI, data, design, video/audio, marketing, writing/translation, admin, finance, legal, HR,
engineering) and adds the domains those sites lack (community organizing, land and ecology, agriculture, trades,
education, care work, governance, research, policy, open source, nonprofit and grants, crafts, logistics).

- `skill-taxonomy.ts` is the only place the seeded tree is edited. `buildSkillSeedSql()` renders it; the migration's
  `-- SEED:BEGIN/END` block must equal that output (`skill-taxonomy.test.ts` fails on drift). Add skills by editing
  the file, then ship a NEW migration that carries only the new rows (same statement shape,
  `ON CONFLICT ("slug") DO NOTHING`); never edit an applied migration. Print with `npx tsx scripts/print-skill-seed-sql.ts`.
- The slug is the identity: lower case, letters and digits joined by hyphens (`C++` is `c-plus-plus`). It is unique
  across all tiers, so the same word cannot be both a specialty and a skill (rename the specialty). The rule lives in
  `slugifySkill` here, in `SkillSlug.From` (.NET) and in the migration's backfill SQL; change all three together.
- Custom skills are `status = UNREVIEWED` nodes, selectable by everyone. An admin either promotes one (`CURATED`) or
  merges it into another node (`MERGED`, `mergedIntoId`); links are repointed and the merged node stops being offered.
- `UserSkill.skill` and `Opportunity.skills` keep their text on purpose: old clients and the feed's interest
  matching read them. `UserSkill.skillNodeId` and `OpportunitySkill` are the structured link used for matching.
- Aliases ("js" for JavaScript) are search words only; they are never stored as skills.
