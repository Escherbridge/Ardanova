import { beforeEach, describe, expect, it, vi } from "vitest";

import { listShippedMigrations } from "~/lib/health/schema-status";

// Fake only the database edge; migration names come from the real prisma/migrations folder.
const { queryRaw } = vi.hoisted(() => ({ queryRaw: vi.fn() }));
vi.mock("~/server/db", () => ({ db: { $queryRaw: queryRaw } }));

async function getHealth() {
  const { GET } = await import("./route");
  const response = await GET();
  return {
    status: response.status,
    body: (await response.json()) as Record<string, unknown>,
  };
}

describe("GET /api/health schema signal", () => {
  beforeEach(() => {
    vi.resetModules();
    queryRaw.mockReset();
  });

  it.each([
    ["ready when every shipped migration is applied", 0, "ready"],
    ["pending when the newest shipped migration is not applied", 1, "pending"],
  ])("reports %s", async (_label, missing, expected) => {
    const shipped = (await listShippedMigrations()).sort();
    const applied = shipped.slice(0, shipped.length - missing);
    queryRaw.mockResolvedValue(
      applied.map((migration_name) => ({ migration_name })),
    );

    const { status, body } = await getHealth();

    expect(status).toBe(200);
    expect(body.status).toBe("alive");
    expect(body.schema).toBe(expected);
  });

  it("stays alive and reports unknown when the database is unreachable", async () => {
    queryRaw.mockRejectedValue(new Error("connection refused"));

    const { status, body } = await getHealth();

    expect(status).toBe(200);
    expect(body.schema).toBe("unknown");
  });
});
