import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";

import { REFERENCE_TAGS, TAG_COLOR_TOKENS, TAG_KINDS } from "./tag-reference";

const sql = readFileSync(
  "prisma/migrations/20261204120000_tag_metadata_and_industry_categories/migration.sql",
  "utf8",
).replace(/^--.*$/gm, "");

/** The seeded rows: ('slug', 'label', 'KIND', 'description', parent|NULL, sector|NULL, colour|NULL, order). */
const seeded = [
  ...sql.matchAll(
    /^\s+\('([a-z0-9-]+)', '((?:[^']|'')*)', '([A-Z_]+)', '((?:[^']|'')*)', (NULL|'[a-z0-9-]+'), (NULL|'[A-Z_]+'), (NULL|'[a-z-]+'), (\d+)\),?$/gm,
  ),
].map(([, slug, label, kind, description, parent, sector, colour, order]) => ({
  slug,
  label: label.replace(/''/g, "'"),
  kind,
  description: description.replace(/''/g, "'"),
  parent: parent === "NULL" ? undefined : parent.slice(1, -1),
  sectorCode: sector === "NULL" ? undefined : sector.slice(1, -1),
  colorToken: colour === "NULL" ? undefined : colour.slice(1, -1),
  order: Number(order),
}));

describe("the client's reference tags match the seeded Tag rows", () => {
  it("row for row, in the same order", () => {
    expect(seeded.map(({ order: _order, ...row }) => row)).toEqual(
      REFERENCE_TAGS.map((tag) => ({
        slug: tag.slug,
        label: tag.label,
        kind: tag.kind,
        description: tag.description,
        parent: tag.parent,
        sectorCode: tag.sectorCode,
        colorToken: tag.colorToken,
      })),
    );
  });

  it("with parents that exist, kinds and colours the CHECK constraints allow, and slugs a hashtag can be", () => {
    const slugs = new Set(REFERENCE_TAGS.map((tag) => tag.slug));
    expect(slugs.size).toBe(REFERENCE_TAGS.length);
    for (const tag of REFERENCE_TAGS) {
      expect(TAG_KINDS).toContain(tag.kind);
      expect(tag.slug).toMatch(/^[a-z0-9][a-z0-9-]{1,39}$/);
      if (tag.parent) expect(slugs.has(tag.parent), tag.slug).toBe(true);
      if (tag.colorToken) expect(TAG_COLOR_TOKENS).toContain(tag.colorToken);
    }
    const kindCheck = /"Tag_kind_check"\s+CHECK \("kind" IN \(([^)]*)\)\)/.exec(
      sql,
    );
    expect(
      kindCheck?.[1].match(/'([A-Z_]+)'/g)?.map((value) => value.slice(1, -1)),
    ).toEqual([...TAG_KINDS]);
    const colourCheck = /"colorToken" IN\s+\(([^)]*)\)/.exec(sql);
    expect(
      colourCheck?.[1]
        .match(/'([a-z-]+)'/g)
        ?.map((value) => value.slice(1, -1)),
    ).toEqual([...TAG_COLOR_TOKENS]);
  });

  it("naming ten industries, each tied to a ProjectCategory label that exists", () => {
    const baseline = readFileSync(
      "prisma/migrations/20260718000000_schema_baseline/migration.sql",
      "utf8",
    );
    const legacy =
      /CREATE TYPE "ProjectCategory" AS ENUM \(([^)]*)\)/.exec(baseline)?.[1] ??
      "";
    const categories = new Set([
      ...[...legacy.matchAll(/'([A-Z_]+)'/g)].map(([, code]) => code),
      ...[
        ...sql.matchAll(
          /ALTER TYPE "ProjectCategory" ADD VALUE IF NOT EXISTS '([A-Z_]+)'/g,
        ),
      ].map(([, code]) => code),
    ]);
    expect(categories.size).toBe(21);
    const industries = REFERENCE_TAGS.filter((tag) => tag.kind === "INDUSTRY");
    expect(industries).toHaveLength(10);
    for (const industry of industries) {
      expect(
        categories.has(industry.sectorCode ?? ""),
        `${industry.slug} -> ${industry.sectorCode}`,
      ).toBe(true);
    }
  });
});
