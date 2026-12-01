import { z } from "zod";

import { TAG_KINDS } from "~/lib/taxonomy/tag-reference";
import { createTRPCRouter, publicProcedure } from "~/server/api/trpc";
import { db } from "~/server/db";

const SLUG = z.string().min(2).max(40);

const tagSelect = {
  slug: true,
  label: true,
  kind: true,
  description: true,
  colorToken: true,
  sectorCode: true,
  parent: { select: { slug: true, label: true, kind: true } },
} as const;

// Meaning for hashtags and project tags; never a gate, so a slug with no row is simply absent from the answer.
export const tagRouter = createTRPCRouter({
  /** Known tags among the given slugs, each with its label, kind, colour token and industry. */
  resolve: publicProcedure
    .input(z.object({ slugs: z.array(SLUG).max(50) }))
    .query(async ({ input }) => {
      const rows = await db.tag.findMany({
        where: { slug: { in: input.slugs }, isActive: true },
        select: tagSelect,
      });
      return rows.map((row) => ({
        slug: row.slug,
        label: row.label,
        kind: row.kind,
        description: row.description,
        colorToken: row.colorToken,
        industry:
          row.kind === "INDUSTRY"
            ? { slug: row.slug, label: row.label }
            : row.parent?.kind === "INDUSTRY"
              ? { slug: row.parent.slug, label: row.parent.label }
              : null,
      }));
    }),

  /** Active tags of one kind (or all), in display order. */
  list: publicProcedure
    .input(z.object({ kind: z.enum(TAG_KINDS).optional() }).optional())
    .query(async ({ input }) => {
      return db.tag.findMany({
        where: { isActive: true, ...(input?.kind ? { kind: input.kind } : {}) },
        orderBy: [{ kind: "asc" }, { sortOrder: "asc" }],
        select: { ...tagSelect, sortOrder: true },
      });
    }),

  /** The industries with how many published projects carry each, for grouping and filters. */
  industries: publicProcedure.query(async () => {
    const rows = await db.tag.findMany({
      where: { isActive: true, kind: "INDUSTRY" },
      orderBy: { sortOrder: "asc" },
      select: {
        slug: true,
        label: true,
        description: true,
        colorToken: true,
        sectorCode: true,
        _count: {
          select: {
            projectTags: { where: { project: { status: { not: "DRAFT" } } } },
          },
        },
      },
    });
    return rows.map(({ _count, ...row }) => ({
      ...row,
      projectCount: _count.projectTags,
    }));
  }),
});
