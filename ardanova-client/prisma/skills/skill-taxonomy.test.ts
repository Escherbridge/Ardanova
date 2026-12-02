import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import {
  buildSkillSeedSql,
  buildSkillTaxonomy,
  slugifySkill,
} from "./skill-taxonomy";

const MIGRATION = path.join(
  __dirname,
  "../migrations/20261207000000_skill_taxonomy/migration.sql",
);

describe("slugifySkill", () => {
  it.each([
    ["C++", "c-plus-plus"],
    ["C#", "c-sharp"],
    ["Monitoring & Observability", "monitoring-and-observability"],
    ["  Node.js   Backend ", "node-js-backend"],
    ["JAVASCRIPT", "javascript"],
    ["ترجمة عربية", "ترجمة-عربية"],
  ])("%s -> %s", (label, slug) => {
    expect(slugifySkill(label)).toBe(slug);
  });
});

describe("seeded skill taxonomy", () => {
  const nodes = buildSkillTaxonomy();
  const byTier = (tier: string) => nodes.filter((n) => n.tier === tier);

  it("has Upwork-parity breadth and the mission domains, three tiers deep", () => {
    expect(byTier("CATEGORY").length).toBeGreaterThanOrEqual(25);
    expect(byTier("SPECIALTY").length).toBeGreaterThanOrEqual(100);
    expect(byTier("SKILL").length).toBeGreaterThanOrEqual(600);
    const categories = byTier("CATEGORY").map((n) => n.label);
    for (const expected of [
      "Web, Mobile & Software Development",
      "AI Services",
      "Design & Creative",
      "Sales & Marketing",
      "Writing & Translation",
      "Admin & Customer Support",
      "Finance & Accounting",
      "Legal",
      "HR & Training",
      "Engineering & Architecture",
      "Data Science & Analytics",
      "Community & Organizing",
      "Land, Ecology & Restoration",
      "Agriculture & Food Systems",
      "Construction & Skilled Trades",
      "Health & Care Work",
      "Governance & Facilitation",
      "Open Source & Maintenance",
      "Nonprofit & Grants",
      "Crafts & Manufacturing",
      "Logistics & Transportation",
    ]) {
      expect(categories).toContain(expected);
    }
  });

  it("links every node to a parent exactly one tier above, with stable slugs", () => {
    const tierOf = new Map(nodes.map((n) => [n.slug, n.tier]));
    const expectedParent = {
      CATEGORY: null,
      SPECIALTY: "CATEGORY",
      SKILL: "SPECIALTY",
    };
    for (const node of nodes) {
      expect(slugifySkill(node.label)).toBe(node.slug);
      const parentTier = node.parentSlug ? tierOf.get(node.parentSlug) : null;
      expect(parentTier ?? null).toBe(expectedParent[node.tier]);
    }
    expect(new Set(nodes.map((n) => n.slug)).size).toBe(nodes.length);
  });

  it("is the exact seed block the migration ships", () => {
    const migration = readFileSync(MIGRATION, "utf8").replace(/\r\n/g, "\n");
    const block = /-- SEED:BEGIN\n([\s\S]*?)\n-- SEED:END/.exec(migration)?.[1];
    expect(block).toBe(buildSkillSeedSql());
  });
});
