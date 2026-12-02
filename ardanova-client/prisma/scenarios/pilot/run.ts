// CLI: tsx prisma/scenarios/pilot/run.ts <seed|verify|remove> [--dry-run]. See README.md.
import { PrismaClient } from "@prisma/client";

import { assertPilotAllowed } from "./guard";
import {
  countAllRows,
  countPilotRows,
  removePilot,
  seedPilot,
  type TableCounts,
} from "./seed";

const print = (title: string, counts: TableCounts) => {
  console.log(`\n${title}`);
  for (const [table, count] of Object.entries(counts)) {
    console.log(`  ${table.padEnd(18)} ${count}`);
  }
};

async function main() {
  const command = process.argv[2];
  const dryRun = process.argv.includes("--dry-run");
  if (command !== "seed" && command !== "verify" && command !== "remove") {
    throw new Error("Usage: run.ts <seed|verify|remove> [--dry-run]");
  }
  const target = await assertPilotAllowed({
    DATABASE_URL: process.env.DATABASE_URL,
    PILOT_SEED_CONFIRM: process.env.PILOT_SEED_CONFIRM,
    PILOT_SEED_DEPLOYMENT_KEY: process.env.PILOT_SEED_DEPLOYMENT_KEY,
    PILOT_SEED_HEALTH_URL: process.env.PILOT_SEED_HEALTH_URL,
  });
  console.log(`Target: ${target.label}${target.loopback ? " (local)" : ""}`);
  // The URL is passed explicitly so a stray .env file can never choose the database.
  const prisma = new PrismaClient({
    datasourceUrl: process.env.DATABASE_URL,
    log: [],
  });
  try {
    if (command === "verify") {
      print("Pilot rows", await countPilotRows(prisma));
      print("All rows in the same tables", await countAllRows(prisma));
    } else if (command === "seed") {
      const result = await seedPilot(prisma, {
        anchor: process.env.PILOT_ANCHOR
          ? new Date(process.env.PILOT_ANCHOR)
          : undefined,
        dryRun,
      });
      print(
        dryRun ? "Planned (nothing written)" : "Inserted this run",
        dryRun ? result.planned : result.inserted,
      );
      if (!dryRun) print("Filled in on existing rows", result.updated);
    } else {
      print("Removed", await removePilot(prisma));
    }
  } finally {
    await prisma.$disconnect();
  }
}

main().catch((error: unknown) => {
  console.error(error instanceof Error ? error.message : error);
  process.exitCode = 1;
});
