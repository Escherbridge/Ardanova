import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("server-only", () => ({}));

const { currentSession, treasury } = vi.hoisted(() => ({
  currentSession: vi.fn<() => Promise<unknown>>(),
  treasury: {
    getStatus: vi.fn(async () => ({
      status: 200,
      data: { ardaValueUsd: 0.02, allocationPercent: 40, profitShare: 12 },
    })),
    getTransactions: vi.fn(async () => ({ status: 200, data: [] })),
  },
}));

vi.mock("~/server/auth", () => ({ auth: currentSession }));
vi.mock("~/lib/api", () => ({ apiClient: { treasury } }));

import { createCallerFactory, createTRPCContext } from "~/server/api/trpc";
import { treasuryRouter } from "./treasury";

async function callerWithRole(role: string) {
  currentSession.mockResolvedValue({
    expires: "2099-01-01T00:00:00Z",
    user: { id: "user-1", role },
  });
  return createCallerFactory(treasuryRouter)(
    await createTRPCContext({ headers: new Headers() }),
  );
}

describe("treasury reads", () => {
  beforeEach(() => vi.clearAllMocks());

  it("refuses policy figures and ledger to a non-admin member", async () => {
    const member = await callerWithRole("INDIVIDUAL");
    await expect(member.getStatus()).rejects.toMatchObject({
      code: "FORBIDDEN",
    });
    await expect(member.getTransactions({})).rejects.toMatchObject({
      code: "FORBIDDEN",
    });
    expect(treasury.getStatus).not.toHaveBeenCalled();
  });

  it("gives a member only the rate, never the policy", async () => {
    const rate = await (await callerWithRole("INDIVIDUAL")).getArdaUsdRate();
    expect(rate).toEqual({ ardaValueUsd: 0.02 });
  });

  it("still serves the admin dashboard its full status", async () => {
    const status = await (await callerWithRole("ADMIN")).getStatus();
    expect(status).toMatchObject({ allocationPercent: 40 });
  });
});
