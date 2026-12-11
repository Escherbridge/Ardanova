import { describe, expect, it, vi } from "vitest";

vi.mock("server-only", () => ({}));

import type { PrismaClient } from "@prisma/client";
import {
  MAX_ACTIVE_AGENT_TOKENS_PER_USER,
  authenticateAgentToken,
  hashAgentToken,
  mintAgentToken,
} from "./agent-tokens";

describe("agent-tokens", () => {
  it("mints prefixed tokens stored solely as SHA-256 hashes and authenticates active bearer tokens", async () => {
    const storedRows = new Map<
      string,
      {
        id: string;
        userId: string;
        label: string;
        tokenHash: string;
        tokenPrefix: string;
        scopes: string[];
        expiresAt: Date;
        lastUsedAt: Date | null;
        revokedAt: Date | null;
        createdAt: Date;
      }
    >();

    const db = {
      agentToken: {
        count: vi.fn(async () => storedRows.size),
        create: vi.fn(async ({ data }: { data: Record<string, unknown> }) => {
          const row = {
            id: "tok-1",
            userId: String(data.userId),
            label: String(data.label),
            tokenHash: String(data.tokenHash),
            tokenPrefix: String(data.tokenPrefix),
            scopes: data.scopes as string[],
            expiresAt: data.expiresAt as Date,
            lastUsedAt: null,
            revokedAt: null,
            createdAt: new Date("2026-12-11T16:00:00Z"),
          };
          storedRows.set(row.tokenHash, row);
          return row;
        }),
        findUnique: vi.fn(
          async ({ where }: { where: { tokenHash: string } }) =>
            storedRows.get(where.tokenHash) ?? null,
        ),
        update: vi.fn(async () => ({})),
      },
    } as unknown as PrismaClient;

    const minted = await mintAgentToken(db, {
      userId: "user-1",
      label: "Claude Crawler",
      scopes: ["feed:read", "notifications:read"],
      expiresInDays: 14,
    });

    expect(minted.rawToken.startsWith("ard_agent_")).toBe(true);
    expect(minted.token.tokenPrefix).toBe(minted.rawToken.slice(0, 14));
    const expectedHash = hashAgentToken(minted.rawToken);
    expect(storedRows.has(expectedHash)).toBe(true);
    expect(storedRows.has(minted.rawToken)).toBe(false);

    const auth = await authenticateAgentToken(db, `Bearer ${minted.rawToken}`);
    expect(auth).toEqual({
      tokenId: "tok-1",
      userId: "user-1",
      scopes: ["feed:read", "notifications:read"],
    });

    expect(
      await authenticateAgentToken(db, "Bearer wrong_prefix_token"),
    ).toBeNull();
    expect(await authenticateAgentToken(db, null)).toBeNull();

    // Mark revoked and confirm fail-closed auth
    storedRows.get(expectedHash)!.revokedAt = new Date();
    expect(
      await authenticateAgentToken(db, `Bearer ${minted.rawToken}`),
    ).toBeNull();
  });

  it("enforces max active tokens cap and rejects empty scopes", async () => {
    const db = {
      agentToken: {
        count: vi.fn(async () => MAX_ACTIVE_AGENT_TOKENS_PER_USER),
      },
    } as unknown as PrismaClient;

    await expect(
      mintAgentToken(db, {
        userId: "user-1",
        label: "Too many",
        scopes: ["feed:read"],
        expiresInDays: 7,
      }),
    ).rejects.toThrow("Maximum 20 active agent credentials");

    await expect(
      mintAgentToken(db, {
        userId: "user-1",
        label: "No scopes",
        scopes: [],
        expiresInDays: 7,
      }),
    ).rejects.toThrow("Select at least one valid scope");
  });
});
