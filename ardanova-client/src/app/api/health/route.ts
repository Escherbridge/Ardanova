import { NextResponse } from "next/server";

import {
  createSchemaStatusProbe,
  listShippedMigrations,
} from "~/lib/health/schema-status";
import { db } from "~/server/db";

export const dynamic = "force-dynamic";

const getSchemaStatus = createSchemaStatusProbe({
  listShippedMigrations: () => listShippedMigrations(),
  listAppliedMigrations: async () => {
    const rows = await db.$queryRaw<{ migration_name: string }[]>`
      SELECT migration_name FROM _prisma_migrations
      WHERE finished_at IS NOT NULL AND rolled_back_at IS NULL`;
    return rows.map((row) => row.migration_name);
  },
});

// Liveness stays 200 whatever the schema says; `schema` is an informational QA signal.
export async function GET() {
  return NextResponse.json(
    {
      status: "alive",
      timestamp: new Date().toISOString(),
      service: "ardanova-client",
      uptimeSeconds: Math.floor(process.uptime()),
      environment: process.env.RAILWAY_ENVIRONMENT_NAME ?? "local",
      commit: process.env.RAILWAY_GIT_COMMIT_SHA ?? null,
      // Opt-in QA target marker; only a test-designated deployment sets it.
      deploymentKey: process.env.DEPLOYMENT_KEY ?? null,
      schema: await getSchemaStatus(),
    },
    { status: 200 },
  );
}
