// Database side of the pilot scenario: seed (insert-if-missing), verify (counts) and remove (by id prefix).
import type { Prisma, PrismaClient } from "@prisma/client";

import {
  buildScenario,
  countRows,
  PILOT_ID_PREFIX,
  type ScenarioRows,
} from "./build";
import { resolveSkillSlug } from "./skills";

type Client = PrismaClient | Prisma.TransactionClient;

const PREFIX = PILOT_ID_PREFIX;
const startsWith = { startsWith: PREFIX };

/** Insert order is dependency order; removal walks it backwards. */
const TABLES = [
  ["places", "place"],
  ["users", "user"],
  ["userSkills", "userSkill"],
  ["guilds", "guild"],
  ["guildMembers", "guildMember"],
  ["guildUpdates", "guildUpdate"],
  ["guildReviews", "guildReview"],
  ["projects", "project"],
  ["projectTags", "projectTag"],
  ["projectMembers", "projectMember"],
  ["projectMilestones", "projectMilestone"],
  ["projectTasks", "projectTask"],
  ["projectUpdates", "projectUpdate"],
  ["tokenConfigs", "projectTokenConfig"],
  ["opportunities", "opportunity"],
  ["opportunitySkills", "opportunitySkill"],
  ["events", "event"],
  ["eventAttendees", "eventAttendee"],
  ["proposals", "proposal"],
  ["votes", "vote"],
  ["products", "product"],
  ["posts", "post"],
  ["postLikes", "postLike"],
  ["userFollows", "userFollow"],
  ["projectFollows", "projectFollow"],
  ["guildFollows", "guildFollow"],
] as const;

type TableKey = (typeof TABLES)[number][0];

export type TableCounts = Record<string, number>;

interface Delegate {
  count(args?: unknown): Promise<number>;
  createMany(args: {
    data: unknown[];
    skipDuplicates: boolean;
  }): Promise<{ count: number }>;
  deleteMany(args: unknown): Promise<{ count: number }>;
}
const delegate = (client: Client, model: string): Delegate =>
  (client as unknown as Record<string, Delegate>)[model];

/** The `where` that selects exactly the pilot-owned rows of a table: every row's id carries the prefix. */
const pilotWhere = (_table: TableKey): unknown => ({ id: startsWith });

/** Envelope posts the feed projector derives from pilot rows, plus field notes the scenario wrote. */
const pilotPostWhere = {
  OR: [
    { id: startsWith },
    { sourceId: startsWith },
    { authorId: { startsWith: `${PREFIX}user-` } },
  ],
};

export async function countPilotRows(client: Client): Promise<TableCounts> {
  const counts: TableCounts = {};
  for (const [table, model] of TABLES) {
    counts[table] = await delegate(client, model).count({
      where: table === "posts" ? pilotPostWhere : pilotWhere(table),
    });
  }
  return counts;
}

/** Whole-table totals, so a before/after comparison proves removal touched nothing else. */
export async function countAllRows(client: Client): Promise<TableCounts> {
  const counts: TableCounts = {};
  for (const [table, model] of TABLES) {
    counts[table] = await delegate(client, model).count();
  }
  return counts;
}

export interface PreflightResult {
  missingTags: string[];
  collisions: string[];
}

/** Refuse to seed when the reference tags are absent or a real row already owns one of our unique keys. */
export async function preflight(
  client: Client,
  rows: ScenarioRows,
): Promise<PreflightResult> {
  const tagIds = [...new Set(rows.projectTags.map((row) => row.tagId))];
  const present = await client.tag.findMany({
    where: { id: { in: tagIds } },
    select: { id: true },
  });
  const have = new Set(present.map((tag) => tag.id));
  const missingTags = tagIds.filter((id) => !have.has(id));

  const notPilot = { NOT: { id: startsWith } };
  const collisions: string[] = [];
  const emails = await client.user.findMany({
    where: { email: { in: rows.users.map((row) => row.email) }, ...notPilot },
    select: { email: true },
  });
  collisions.push(...emails.map((row) => `user ${row.email}`));
  const projects = await client.project.findMany({
    where: { slug: { in: rows.projects.map((row) => row.slug) }, ...notPilot },
    select: { slug: true },
  });
  collisions.push(...projects.map((row) => `project ${row.slug}`));
  const guilds = await client.guild.findMany({
    where: { slug: { in: rows.guilds.map((row) => row.slug) }, ...notPilot },
    select: { slug: true },
  });
  collisions.push(...guilds.map((row) => `guild ${row.slug}`));
  const events = await client.event.findMany({
    where: { slug: { in: rows.events.map((row) => row.slug) }, ...notPilot },
    select: { slug: true },
  });
  collisions.push(...events.map((row) => `event ${row.slug}`));
  const opportunities = await client.opportunity.findMany({
    where: {
      slug: { in: rows.opportunities.map((row) => row.slug) },
      ...notPilot,
    },
    select: { slug: true },
  });
  collisions.push(...opportunities.map((row) => `opportunity ${row.slug}`));
  return { missingTags, collisions };
}

export interface SeedResult {
  inserted: TableCounts;
  planned: TableCounts;
  /** Existing pilot rows that gained a place, a skill link or the verified tier this run. */
  updated: TableCounts;
}

/** Taxonomy node ids by slug, for the slugs the scenario's skill words resolve to. */
async function skillNodeIds(
  client: Client,
  words: readonly string[],
): Promise<Map<string, string>> {
  const slugs = [
    ...new Set(words.flatMap((word) => resolveSkillSlug(word) ?? [])),
  ];
  const nodes = await client.skillNode.findMany({
    where: { slug: { in: slugs }, isActive: true },
    select: { id: true, slug: true },
  });
  return new Map(nodes.map((node) => [node.slug, node.id]));
}

/** One link per (opportunity, node): two words that map to the same node collapse to the first. */
function opportunitySkillRows(
  rows: ScenarioRows,
  nodeIds: ReadonlyMap<string, string>,
) {
  const seen = new Set<string>();
  const data: { id: string; opportunityId: string; skillNodeId: string }[] = [];
  for (const row of rows.opportunitySkills) {
    const slug = resolveSkillSlug(row.skill);
    const skillNodeId = slug ? nodeIds.get(slug) : undefined;
    if (!skillNodeId) continue;
    const key = `${row.opportunityId}:${skillNodeId}`;
    if (seen.has(key)) continue;
    seen.add(key);
    data.push({ id: row.id, opportunityId: row.opportunityId, skillNodeId });
  }
  return data;
}

interface Updatable {
  findMany(args: unknown): Promise<{ id: string }[]>;
  update(args: unknown): Promise<unknown>;
}

/** Hosts whose place (and work mode) is filled in on pilot rows seeded before places existed. */
const GEO_HOSTS = [
  ["projects", "project", "placeId", ["workMode", "placeId"]],
  ["projectTasks", "projectTask", "placeId", ["workMode", "placeId"]],
  ["guilds", "guild", "placeId", ["workMode", "placeId"]],
  [
    "opportunities",
    "opportunity",
    "placeId",
    ["workMode", "placeId", "isRemote"],
  ],
  ["events", "event", "placeId", ["placeId"]],
  ["users", "user", "homePlaceId", ["homePlaceId", "travelRadiusKm"]],
] as const;

/**
 * Pilot rows seeded before places existed keep their ids and createMany never updates, so the place,
 * work mode, verified tier and skill links are filled in here, only where still empty. Nothing already
 * set is overwritten, so a second run finds nothing to fill.
 */
async function fillEmpty(
  client: Client,
  rows: ScenarioRows,
): Promise<TableCounts> {
  const updated: TableCounts = {};
  for (const [table, model, gate, write] of GEO_HOSTS) {
    const host = delegate(client, model) as unknown as Updatable;
    const wanted = (rows[table] as unknown as Record<string, unknown>[]).filter(
      (row) => row[gate] != null,
    );
    const empty = await host.findMany({
      where: {
        id: { in: wanted.map((row) => row.id as string) },
        [gate]: null,
      },
      select: { id: true },
    });
    const byId = new Map(wanted.map((row) => [row.id as string, row]));
    for (const { id } of empty) {
      const row = byId.get(id)!;
      await host.update({
        where: { id },
        data: Object.fromEntries(
          (write as readonly string[]).map((name) => [name, row[name]]),
        ),
      });
    }
    updated[table] = empty.length;
  }

  // The verified tier on demo members that predate it; a member already above ANONYMOUS is left alone.
  updated.verified = (
    await client.user.updateMany({
      where: { id: startsWith, verificationLevel: "ANONYMOUS" },
      data: { verificationLevel: "VERIFIED" },
    })
  ).count;

  // The structured skill link on demo members' free-text skills, where the word has a taxonomy node.
  const nodeIds = await skillNodeIds(
    client,
    rows.userSkills.map((row) => row.skill),
  );
  const idsBySlug = new Map<string, string[]>();
  for (const row of rows.userSkills) {
    const slug = resolveSkillSlug(row.skill);
    if (!slug || !nodeIds.has(slug)) continue;
    idsBySlug.set(slug, [...(idsBySlug.get(slug) ?? []), row.id!]);
  }
  let linked = 0;
  for (const [slug, ids] of idsBySlug) {
    linked += (
      await client.userSkill.updateMany({
        // Empty, or parked on a custom (UNREVIEWED) node by the taxonomy migration's backfill of the free text.
        where: {
          id: { in: ids },
          OR: [{ skillNodeId: null }, { skillNode: { status: "UNREVIEWED" } }],
        },
        data: { skillNodeId: nodeIds.get(slug)! },
      })
    ).count;
  }
  updated.userSkillLinks = linked;
  return updated;
}

/** Insert whatever is missing, never update: a second run writes nothing. */
export async function seedPilot(
  prisma: PrismaClient,
  options: { anchor?: Date; dryRun?: boolean } = {},
): Promise<SeedResult> {
  const rows = buildScenario(options.anchor);
  const planned = countRows(rows);
  const check = await preflight(prisma, rows);
  if (check.missingTags.length > 0) {
    throw new Error(
      `Reference tags are missing (${check.missingTags.slice(0, 3).join(", ")}...). Apply the 20261204120000 migration first.`,
    );
  }
  if (check.collisions.length > 0) {
    throw new Error(
      `Existing non-pilot rows own keys the scenario needs: ${check.collisions.join("; ")}`,
    );
  }
  const inserted: TableCounts = {};
  if (options.dryRun) return { inserted, planned, updated: {} };

  let updated: TableCounts = {};
  await prisma.$transaction(
    async (transaction) => {
      const nodeIds = await skillNodeIds(
        transaction,
        rows.opportunitySkills.map((row) => row.skill),
      );
      for (const [table, model] of TABLES) {
        const data =
          table === "opportunitySkills"
            ? opportunitySkillRows(rows, nodeIds)
            : (rows[table as keyof ScenarioRows] as unknown[]);
        const result = await delegate(transaction, model).createMany({
          data,
          skipDuplicates: true,
        });
        inserted[table] = result.count;
      }
      updated = await fillEmpty(transaction, rows);
    },
    { timeout: 300_000, maxWait: 30_000 },
  );
  return { inserted, planned, updated };
}

/** Delete exactly the pilot rows, children first. Other rows are never selected. */
export async function removePilot(prisma: PrismaClient): Promise<TableCounts> {
  const removed: TableCounts = {};
  await prisma.$transaction(
    async (transaction) => {
      // Rows other code hung off pilot rows: feed cards the projector derived, plus alerts and activity.
      for (const [table, model] of [...TABLES].reverse()) {
        if (table === "posts") {
          await transaction.postLike.deleteMany({
            where: { post: pilotPostWhere },
          });
          await transaction.postComment.deleteMany({
            where: { post: pilotPostWhere },
          });
          await transaction.postBookmark.deleteMany({
            where: { post: pilotPostWhere },
          });
          await transaction.postShare.deleteMany({
            where: { post: pilotPostWhere },
          });
        }
        if (table === "users") {
          await transaction.notification.deleteMany({
            where: { userId: startsWith },
          });
          await transaction.activity.deleteMany({
            where: { userId: startsWith },
          });
        }
        const where = table === "posts" ? pilotPostWhere : pilotWhere(table);
        const result = await delegate(transaction, model).deleteMany({ where });
        removed[table] = result.count;
      }
    },
    { timeout: 180_000, maxWait: 30_000 },
  );
  return removed;
}
