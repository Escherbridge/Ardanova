import { readdir } from "node:fs/promises";
import path from "node:path";

/** "ready" when every migration shipped in the image is applied; "unknown" when the check itself fails. See prisma/migrations/README.md §Deploys. */
export type SchemaStatus = "ready" | "pending" | "unknown";

export interface SchemaStatusSources {
  listShippedMigrations: () => Promise<string[]>;
  listAppliedMigrations: () => Promise<string[]>;
  now?: () => number;
  cacheMs?: number;
  timeoutMs?: number;
}

const migrationDirectoryPattern = /^\d{14}_/;

/** Migration directory names under prisma/migrations relative to the process cwd (/app in the image). */
export async function listShippedMigrations(
  migrationsDirectory = path.join(process.cwd(), "prisma", "migrations"),
): Promise<string[]> {
  const entries = await readdir(migrationsDirectory, { withFileTypes: true });
  return entries
    .filter(
      (entry) =>
        entry.isDirectory() && migrationDirectoryPattern.test(entry.name),
    )
    .map((entry) => entry.name);
}

/** Cached schema-status probe; at most one database query per cache window. */
export function createSchemaStatusProbe(sources: SchemaStatusSources) {
  const now = sources.now ?? Date.now;
  const cacheMs = sources.cacheMs ?? 30_000;
  const timeoutMs = sources.timeoutMs ?? 2_000;
  let cached: { status: SchemaStatus; at: number } | undefined;

  async function compute(): Promise<SchemaStatus> {
    const [shipped, applied] = await Promise.all([
      sources.listShippedMigrations(),
      sources.listAppliedMigrations(),
    ]);
    const appliedNames = new Set(applied);
    return shipped.every((name) => appliedNames.has(name))
      ? "ready"
      : "pending";
  }

  return async function getSchemaStatus(): Promise<SchemaStatus> {
    if (cached && now() - cached.at < cacheMs) return cached.status;
    let timer: ReturnType<typeof setTimeout> | undefined;
    const timeout = new Promise<SchemaStatus>((resolve) => {
      timer = setTimeout(() => resolve("unknown"), timeoutMs);
    });
    const status = await Promise.race([
      compute().catch(() => "unknown" as const),
      timeout,
    ]);
    clearTimeout(timer);
    cached = { status, at: now() };
    return status;
  };
}
