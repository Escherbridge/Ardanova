import { createTRPCClient, httpLink } from "@trpc/client";
import { fetchRequestHandler } from "@trpc/server/adapters/fetch";
import superjson from "superjson";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("server-only", () => ({}));
vi.mock("~/server/auth", () => ({
  auth: async () => ({
    expires: "2099-01-01T00:00:00Z",
    user: { id: "member-1", role: "INDIVIDUAL" },
  }),
}));
vi.mock("~/server/admin-api-client", () => ({ getAdminApiClient: vi.fn() }));
vi.mock("~/lib/api", async () => {
  const { BaseApiClient } = await import("~/lib/api/base-client");
  const { PayoutsEndpoint } = await import(
    "~/lib/api/ardanova/endpoints/payouts"
  );
  const backend = new BaseApiClient({ baseUrl: "https://api.example.test" });
  return {
    apiClient: {
      payouts: new PayoutsEndpoint(backend),
      get: (endpoint: string) => backend.get(endpoint),
      post: (endpoint: string, body?: unknown) => backend.post(endpoint, body),
    },
  };
});

const { createTRPCContext, createTRPCRouter } = await import(
  "~/server/api/trpc"
);
const { payoutsRouter } = await import("./payouts");
const { PayoutsEndpoint } = await import(
  "~/lib/api/ardanova/endpoints/payouts"
);
const { moneyCodeOf } = await import("~/lib/commerce/money-refusal");

const router = createTRPCRouter({ payouts: payoutsRouter });
const browser = createTRPCClient<typeof router>({
  links: [
    httpLink({
      url: "http://localhost:3000/api/trpc",
      transformer: superjson,
      fetch: (input, init) =>
        fetchRequestHandler({
          endpoint: "/api/trpc",
          req: new Request(input as RequestInfo, init as RequestInit),
          router,
          createContext: ({ req }) =>
            createTRPCContext({ headers: req.headers }),
        }),
    }),
  ],
});

beforeEach(() => {
  vi.stubEnv("ACTOR_ASSERTION_HMAC_KEY", "k".repeat(64));
});
afterEach(() => {
  vi.unstubAllGlobals();
  vi.unstubAllEnvs();
});

describe("legacy keyless money procedures are gone", () => {
  it.each(["sellUnits", "beginWithdrawDestinationSetup"])(
    "payouts.%s is no longer callable, and nothing posts a keyless sale",
    (name) => {
      expect(Object.keys(payoutsRouter._def.procedures)).not.toContain(name);
      expect(
        (PayoutsEndpoint.prototype as unknown as Record<string, unknown>)
          .requestPayout,
      ).toBeUndefined();
    },
  );
});

describe("a withdrawal answer with no body is not 'nothing was sent'", () => {
  it("keeps the saved key (no money code) and does not promise nothing moved", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => new Response(null, { status: 200 })),
    );

    const failure = await browser.payouts.withdraw
      .mutate({ requestKey: "saved-key-1", amountMinorUnits: 500 })
      .then(
        () => null,
        (error: unknown) => error as Error,
      );

    expect(failure).not.toBeNull();
    expect(failure!.message).not.toMatch(/nothing was sent/i);
    expect(failure!.message).toMatch(/saved request/i);
    expect(moneyCodeOf(failure)).toBeNull();
  });
});
