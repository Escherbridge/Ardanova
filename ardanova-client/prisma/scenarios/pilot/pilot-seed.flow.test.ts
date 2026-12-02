// Real-Postgres flow: migrate a throwaway database, seed twice, read it back, remove it. Needs ARDANOVA_TEST_POSTGRES.
import { execFileSync } from "node:child_process";
import { randomBytes } from "node:crypto";
import path from "node:path";

import { PrismaClient } from "@prisma/client";
import { afterAll, beforeAll, describe, expect, it } from "vitest";

import { buildScenario, countRows } from "./build";
import { countAllRows, countPilotRows, removePilot, seedPilot } from "./seed";

const server = process.env.ARDANOVA_TEST_POSTGRES;
const anchor = new Date("2026-12-02T09:00:00Z");
const MONEY_TABLES = [
  "PayoutRequest",
  "PayoutSaleQuote",
  "CashOutIntent",
  "FundingIntent",
  "EconomicSettlement",
  "EconomicOutbox",
  "TokenAllocation",
  "TokenBalance",
  "ProjectInvestment",
  "HoldOpenIntent",
  "ReleaseMandateAttempt",
  "TaskCommerceAgreement",
  "TaskEscrow",
] as const;

describe.skipIf(!server)("the pilot scenario on a migrated Postgres", () => {
  const database = `ardanova_pilot_flow_${randomBytes(5).toString("hex")}`;
  let admin: PrismaClient;
  let prisma: PrismaClient;

  /** `Host=...;Port=...;Username=...;Password=...` (the backend test format) as a postgres:// URL. */
  const urlFor = (name: string) => {
    const parts = Object.fromEntries(
      (server ?? "")
        .split(";")
        .filter(Boolean)
        .map((pair) => pair.split("=") as [string, string]),
    );
    const credentials = `${encodeURIComponent(parts.Username)}:${encodeURIComponent(parts.Password)}`;
    return `postgresql://${credentials}@${parts.Host}:${parts.Port}/${name}`;
  };

  beforeAll(async () => {
    admin = new PrismaClient({ datasourceUrl: urlFor("postgres"), log: [] });
    await admin.$executeRawUnsafe(`CREATE DATABASE "${database}"`);
    execFileSync(
      process.execPath,
      [path.resolve("node_modules/prisma/build/index.js"), "migrate", "deploy"],
      {
        env: { ...process.env, DATABASE_URL: urlFor(database) },
        stdio: "pipe",
      },
    );
    prisma = new PrismaClient({ datasourceUrl: urlFor(database), log: [] });
  }, 240_000);

  afterAll(async () => {
    await prisma?.$disconnect();
    await admin?.$executeRawUnsafe(
      `DROP DATABASE IF EXISTS "${database}" WITH (FORCE)`,
    );
    await admin?.$disconnect();
  }, 60_000);

  const moneyRows = async () => {
    let total = 0;
    for (const table of MONEY_TABLES) {
      const [row] = await prisma.$queryRawUnsafe<{ count: bigint }[]>(
        `SELECT count(*) AS count FROM "${table}"`,
      );
      total += Number(row.count);
    }
    return total;
  };

  it("seeds every object once, changes nothing on a second run, and removes exactly its own rows", async () => {
    // A real member, a real project and a QA persona that must survive everything below.
    await prisma.user.createMany({
      data: [
        { id: "real-member-1", email: "real@example.org", name: "Real Member" },
        {
          id: "qa-ready-member",
          email: "qa-ready-member@qa.ardanova.test",
          name: "QA Ready",
        },
      ],
    });
    await prisma.project.create({
      data: {
        id: "real-project-1",
        title: "A real project",
        slug: "a-real-project",
        description: "d",
        problemStatement: "p",
        solution: "s",
        createdById: "real-member-1",
      },
    });
    const baseline = await countAllRows(prisma);
    const planned = countRows(buildScenario(anchor));

    const first = await seedPilot(prisma, { anchor });
    // Skill links only exist for words the taxonomy knows; every other table is written whole.
    const linked = first.inserted.opportunitySkills;
    expect(linked).toBeGreaterThan(0);
    expect(linked).toBeLessThanOrEqual(planned.opportunitySkills);
    const expected = { ...planned, opportunitySkills: linked };
    expect(first.inserted).toEqual(expected);
    expect(await countPilotRows(prisma)).toEqual(expected);

    const second = await seedPilot(prisma, { anchor });
    expect(Object.values(second.inserted).every((count) => count === 0)).toBe(
      true,
    );
    expect(Object.values(second.updated).every((count) => count === 0)).toBe(
      true,
    );
    expect(await countPilotRows(prisma)).toEqual(expected);

    // The object counts the pilot promises.
    expect(planned).toMatchObject({
      projects: 30,
      guilds: 9,
      events: 11,
      proposals: 9,
    });
    expect(planned.users).toBeGreaterThanOrEqual(45);
    expect(planned.products).toBeGreaterThanOrEqual(10);

    // Industry grouping through the join: every industry groups at least its own three projects (a project may
    // also carry a second industry's tag), and every project falls under at least one.
    const byIndustry = await prisma.$queryRaw<
      { slug: string; projects: bigint }[]
    >`
      SELECT t."slug", count(*) AS projects
      FROM "ProjectTag" pt JOIN "Tag" t ON t."id" = pt."tagId" JOIN "Project" p ON p."id" = pt."projectId"
      WHERE t."kind" = 'INDUSTRY' AND p."id" LIKE 'pilot-%'
      GROUP BY t."slug"`;
    expect(byIndustry).toHaveLength(10);
    expect(byIndustry.every((row) => Number(row.projects) >= 3)).toBe(true);
    const [{ distinct }] = await prisma.$queryRaw<{ distinct: bigint }[]>`
      SELECT count(DISTINCT pt."projectId") AS distinct
      FROM "ProjectTag" pt JOIN "Tag" t ON t."id" = pt."tagId"
      WHERE t."kind" = 'INDUSTRY' AND pt."projectId" LIKE 'pilot-%'`;
    expect(Number(distinct)).toBe(30);

    // Demo members cannot sign in: no linked account, no session, an undeliverable address, no verified email.
    const demo = await prisma.user.findMany({
      where: { id: { startsWith: "pilot-" } },
      include: { accounts: true },
    });
    expect(
      demo.every(
        (user) =>
          user.accounts.length === 0 &&
          user.emailVerified === null &&
          user.email.endsWith(".test"),
      ),
    ).toBe(true);

    // Nothing a money worker reads was written.
    expect(await moneyRows()).toBe(0);

    // Real rows are untouched by the seed.
    expect(
      await prisma.user.count({
        where: { id: { in: ["real-member-1", "qa-ready-member"] } },
      }),
    ).toBe(2);

    const removed = await removePilot(prisma);
    expect(removed.projects).toBe(30);
    expect(await countAllRows(prisma)).toEqual(baseline);
    expect(
      Object.values(await countPilotRows(prisma)).every((count) => count === 0),
    ).toBe(true);
    expect(
      await prisma.user.count({
        where: { id: { in: ["real-member-1", "qa-ready-member"] } },
      }),
    ).toBe(2);
    expect(
      await prisma.project.count({ where: { id: "real-project-1" } }),
    ).toBe(1);

    // Removal is repeatable.
    const again = await removePilot(prisma);
    expect(Object.values(again).every((count) => count === 0)).toBe(true);
  }, 240_000);

  it("fills places, work mode, the verified tier and skill links into rows seeded before they existed, once", async () => {
    await seedPilot(prisma, { anchor });
    // Put the rows back as the first pilot seed left them: no place, remote, anonymous, no skill node.
    await prisma.project.updateMany({
      where: { id: { startsWith: "pilot-" } },
      data: { placeId: null, workMode: "REMOTE" },
    });
    await prisma.projectTask.updateMany({
      where: { id: { startsWith: "pilot-" } },
      data: { placeId: null, workMode: "REMOTE" },
    });
    await prisma.user.updateMany({
      where: { id: { startsWith: "pilot-" } },
      data: { homePlaceId: null, verificationLevel: "ANONYMOUS" },
    });
    await prisma.userSkill.updateMany({
      where: { id: { startsWith: "pilot-" } },
      data: { skillNodeId: null },
    });
    // The taxonomy migration's backfill parks free text on custom nodes; the seed moves mapped words to curated ones.
    const custom = await prisma.skillNode.create({
      data: {
        slug: "postgis",
        label: "postgis",
        tier: "SKILL",
        status: "UNREVIEWED",
      },
    });
    await prisma.userSkill.updateMany({
      where: { id: { startsWith: "pilot-" }, skill: "postgis" },
      data: { skillNodeId: custom.id },
    });
    // A member who has since moved on keeps what they have.
    await prisma.user.update({
      where: { id: "pilot-user-marisol-vance" },
      data: { verificationLevel: "PRO" },
    });

    const filled = await seedPilot(prisma, { anchor });
    const scenario = buildScenario(anchor);
    const wantedProjects = scenario.projects.filter((row) => row.placeId);
    expect(filled.updated.projects).toBe(wantedProjects.length);
    expect(filled.updated.users).toBe(scenario.users.length);
    expect(filled.updated.verified).toBe(scenario.users.length - 1);
    expect(filled.updated.userSkillLinks).toBeGreaterThan(0);
    const postgis = await prisma.userSkill.findMany({
      where: { id: { startsWith: "pilot-" }, skill: "postgis" },
      include: { skillNode: true },
    });
    expect(postgis.length).toBeGreaterThan(0);
    expect(
      postgis.every(
        (row) =>
          row.skillNode?.slug === "postgresql" &&
          row.skillNode.status === "CURATED",
      ),
    ).toBe(true);
    expect(
      await prisma.project.count({
        where: { id: { startsWith: "pilot-" }, workMode: "ON_SITE" },
      }),
    ).toBe(wantedProjects.filter((row) => row.workMode === "ON_SITE").length);
    expect(
      (
        await prisma.user.findUniqueOrThrow({
          where: { id: "pilot-user-marisol-vance" },
        })
      ).verificationLevel,
    ).toBe("PRO");

    const again = await seedPilot(prisma, { anchor });
    expect(Object.values(again.updated).every((count) => count === 0)).toBe(
      true,
    );
    await removePilot(prisma);
    expect(await prisma.place.count()).toBe(0);
  }, 240_000);

  it("refuses to seed over a real project that already owns one of the scenario's slugs", async () => {
    await prisma.project.create({
      data: {
        id: "real-project-2",
        title: "Not ours",
        slug: "plantgeo-regional-atlas",
        description: "d",
        problemStatement: "p",
        solution: "s",
        createdById: "real-member-1",
      },
    });
    await expect(seedPilot(prisma, { anchor })).rejects.toThrow(
      /project plantgeo-regional-atlas/,
    );
    expect((await countPilotRows(prisma)).projects).toBe(0);
    await prisma.project.delete({ where: { id: "real-project-2" } });
  });

  it("removes feed cards derived from pilot rows along with them", async () => {
    await seedPilot(prisma, { anchor });
    // What the projector writes: an envelope owned by a pilot author, pointing at a pilot source.
    await prisma.post.create({
      data: {
        id: "envelope-1",
        authorId: "pilot-user-marisol-vance",
        projectId: "pilot-project-plantgeo-regional-atlas",
        type: "PROJECT_LAUNCHED",
        content: "",
        sourceType: "PROJECT",
        sourceId: "pilot-project-plantgeo-regional-atlas",
      },
    });
    await prisma.postLike.create({
      data: {
        id: "like-by-real",
        postId: "envelope-1",
        userId: "real-member-1",
      },
    });
    await removePilot(prisma);
    expect(await prisma.post.count({ where: { id: "envelope-1" } })).toBe(0);
    expect(await prisma.postLike.count({ where: { id: "like-by-real" } })).toBe(
      0,
    );
    expect(await prisma.user.count({ where: { id: "real-member-1" } })).toBe(1);
  }, 120_000);
});
