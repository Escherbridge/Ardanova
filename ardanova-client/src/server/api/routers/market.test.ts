import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("server-only", () => ({}));

const { currentSession, market } = vi.hoisted(() => ({
  currentSession: vi.fn<() => Promise<unknown>>(),
  market: { getProjects: vi.fn() },
}));

vi.mock("~/server/auth", () => ({ auth: currentSession }));
vi.mock("~/lib/api", () => ({ apiClient: { market } }));

import { marketRowFixture } from "~/components/market/row-fixture";
import { getActorAssertion } from "~/server/actor-assertion";
import { createCallerFactory, createTRPCContext } from "~/server/api/trpc";
import { marketRouter } from "./market";

async function callerFor(session: unknown) {
  currentSession.mockResolvedValue(session);
  return createCallerFactory(marketRouter)(
    await createTRPCContext({ headers: new Headers() }),
  );
}

describe("market reads", () => {
  beforeEach(() => vi.clearAllMocks());

  /** Visibility is the API's, decided for whoever the assertion names: the BFF must sign as the session user. */
  it("signs the read as the signed-in user, and as nobody when signed out", async () => {
    process.env.ACTOR_ASSERTION_HMAC_KEY =
      "market-test-signing-key-at-least-32-bytes";
    const signed: Array<string | undefined> = [];
    market.getProjects.mockImplementation(async () => {
      const payload = getActorAssertion({
        method: "GET",
        url: "/api/market/projects",
      })?.split(".")[0];
      signed.push(
        payload
          ? (
              JSON.parse(Buffer.from(payload, "base64url").toString()) as {
                subject: string;
              }
            ).subject
          : undefined,
      );
      return { status: 200, data: { items: [], nextCursor: null } };
    });

    await (
      await callerFor({
        expires: "2099-01-01T00:00:00Z",
        user: { id: "user-ada", role: "INDIVIDUAL" },
      })
    ).getPage({});
    await (await callerFor(null)).getPage({});

    expect(signed).toEqual(["user-ada", undefined]);
  });

  it("refuses a response that breaks the contract instead of rendering half a table", async () => {
    const broken = marketRowFixture() as unknown as Record<string, unknown>;
    delete broken.funding;
    market.getProjects.mockResolvedValue({
      status: 200,
      data: { items: [broken], nextCursor: null },
    });

    await expect((await callerFor(null)).getPage({})).rejects.toMatchObject({
      code: "BAD_GATEWAY",
    });
  });
});
