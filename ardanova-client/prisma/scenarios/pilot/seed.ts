// Database side of the pilot scenario: seed (insert-if-missing), verify (counts) and remove (by id prefix).
import type { Prisma, PrismaClient } from "@prisma/client";

import {
  buildScenario,
  countRows,
  PILOT_ID_PREFIX,
  type ScenarioRows,
} from "./build";

type Client = PrismaClient | Prisma.TransactionClient;

const PREFIX = PILOT_ID_PREFIX;
const startsWith = { startsWith: PREFIX };

/** Insert order is dependency order; removal walks it backwards. */
const TABLES = [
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
  if (options.dryRun) return { inserted, planned };

  await prisma.$transaction(
    async (transaction) => {
      for (const [table, model] of TABLES) {
        const data = rows[table as keyof ScenarioRows] as unknown[];
        const result = await delegate(transaction, model).createMany({
          data,
          skipDuplicates: true,
        });
        inserted[table] = result.count;
      }
    },
    { timeout: 180_000, maxWait: 30_000 },
  );
  return { inserted, planned };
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
