import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("server-only", () => ({}));
vi.mock("~/server/auth", () => ({
  auth: async () => ({
    expires: "2099-01-01T00:00:00Z",
    user: { id: "member-1" },
  }),
}));
// Real endpoint over the real BaseApiClient; only fetch is faked below.
vi.mock("~/lib/api", async () => {
  const { BaseApiClient } = await import("~/lib/api/base-client");
  const { TokenBalancesEndpoint } = await import(
    "~/lib/api/ardanova/endpoints/token-balances"
  );
  return {
    apiClient: {
      tokenBalances: new TokenBalancesEndpoint(
        new BaseApiClient({ baseUrl: "http://backend.test" }),
      ),
    },
  };
});

import { createCallerFactory, createTRPCContext } from "~/server/api/trpc";
import { tokenBalancesRouter } from "./token-balances";

async function getArdaBalance() {
  const caller = createCallerFactory(tokenBalancesRouter)(
    await createTRPCContext({ headers: new Headers() }),
  );
  return caller.getArdaBalance();
}

describe("tokenBalances.getArdaBalance for members without an account", () => {
  beforeEach(() => vi.stubEnv("ACTOR_ASSERTION_HMAC_KEY", "k".repeat(32)));
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.unstubAllEnvs();
  });

  it("answers setup-needed (null), not an error, when the API says setup_required", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async () =>
        Response.json(
          { error: "No custodial account yet.", code: "setup_required" },
          { status: 409 },
        ),
      ),
    );
    await expect(getArdaBalance()).resolves.toBeNull();
  });

  it("still fails on any other refusal, including a 409 without that code", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async () =>
        Response.json({ error: "Another conflict." }, { status: 409 }),
      ),
    );
    await expect(getArdaBalance()).rejects.toMatchObject({
      code: "BAD_REQUEST",
    });
  });

  it("names the platform-unit-not-created refusal so the page can word it honestly", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async () =>
        Response.json(
          {
            error: "The platform unit has not been created.",
            code: "platform_unit_missing",
          },
          { status: 400 },
        ),
      ),
    );
    await expect(getArdaBalance()).rejects.toMatchObject({
      message: "PLATFORM_UNIT_MISSING",
    });
  });

  it("returns the balance when the API has one", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => Response.json({ id: "arda:member-1", balance: 700 })),
    );
    await expect(getArdaBalance()).resolves.toMatchObject({ balance: 700 });
  });
});
