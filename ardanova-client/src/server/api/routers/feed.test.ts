import { beforeEach, describe, expect, it, vi } from "vitest";
import { TRPCError } from "@trpc/server";

vi.mock("server-only", () => ({}));

const { currentSession, feed } = vi.hoisted(() => ({
  currentSession: vi.fn<() => Promise<unknown>>(),
  feed: { getPage: vi.fn(), publish: vi.fn() },
}));

vi.mock("~/server/auth", () => ({ auth: currentSession }));
vi.mock("~/lib/api", () => ({ apiClient: { feed } }));

import { createCallerFactory, createTRPCContext } from "~/server/api/trpc";
import { getActorAssertion } from "~/server/actor-assertion";
import { readRetryAfterSeconds } from "~/server/api/retry-after-error";
import { feedRouter } from "./feed";

/** A .NET FeedCardDto as the API serializes it. */
function card(overrides: Partial<Record<string, unknown>> = {}) {
  return {
    id: "post-1",
    postType: "PROJECT_UPDATE",
    sourceType: "PROJECT_UPDATE",
    occurredAt: "2026-10-31T09:00:00Z",
    author: { id: "user-b", name: "Bo Builder", image: null },
    title: "South wall framed",
    body: "Framed the south wall today #carpentry",
    bodyIsUserWritten: true,
    hashtags: ["carpentry"],
    project: {
      id: "project-1",
      title: "Barn raising",
      slug: "barn-raising",
      summary: null,
      sectors: ["CONSTRUCTION"],
    },
    guild: null,
    opportunity: null,
    event: null,
    funding: null,
    thread: null,
    counters: { likes: 2, replies: 1, shares: 0 },
    viewer: { isMember: false, isFollowing: true, canClaim: false },
    isDiscovery: false,
    reasons: [
      {
        kind: "FollowedProject",
        text: "Because you follow Barn raising",
        about: "PROJECT",
        aboutId: "project-1",
      },
    ],
    ...overrides,
  };
}

async function signedOutCaller() {
  currentSession.mockResolvedValue(null);
  return createCallerFactory(feedRouter)(
    await createTRPCContext({ headers: new Headers() }),
  );
}

describe("feed reads", () => {
  beforeEach(() => vi.clearAllMocks());

  /**
   * The API adds envelope kinds (PostType) and reason kinds before this client redeploys. A page carrying
   * one must still render the rest of the scroll, not fail the whole read.
   */
  it("tolerates an unknown post type and reason kind without failing the page", async () => {
    feed.getPage.mockResolvedValue({
      status: 200,
      data: {
        items: [
          card({
            id: "post-2",
            postType: "HARVEST_LOGGED",
            reasons: [
              {
                kind: "SeasonalPick",
                text: "In season",
                about: null,
                aboutId: null,
              },
            ],
          }),
          card(),
        ],
        nextCursor: "opaque",
      },
    });

    const page = await (await signedOutCaller()).getPage({ limit: 20 });

    expect(page.items.map((item) => item.postType)).toEqual([
      "HARVEST_LOGGED",
      "PROJECT_UPDATE",
    ]);
    expect(page.nextCursor).toBe("opaque");
  });

  /**
   * The API ranks and filters for whoever the assertion names, so the BFF must sign as the session user -
   * never as nobody (PUBLIC only) and never as a value the caller supplied.
   */
  it("signs the API read as the signed-in session user", async () => {
    process.env.ACTOR_ASSERTION_HMAC_KEY =
      "feed-test-signing-key-at-least-32-bytes";
    let signedSubject: string | undefined;
    feed.getPage.mockImplementation(async () => {
      const assertion = getActorAssertion({ method: "GET", url: "/api/feed" });
      const payload = assertion?.split(".")[0];
      signedSubject = payload
        ? (
            JSON.parse(Buffer.from(payload, "base64url").toString()) as {
              subject: string;
            }
          ).subject
        : undefined;
      return { status: 200, data: { items: [], nextCursor: null } };
    });
    currentSession.mockResolvedValue({
      expires: "2099-01-01T00:00:00Z",
      user: { id: "user-ada", role: "INDIVIDUAL" },
    });
    const caller = createCallerFactory(feedRouter)(
      await createTRPCContext({ headers: new Headers() }),
    );

    await caller.getPage({ limit: 20 });

    expect(signedSubject).toBe("user-ada");
  });

  it.each([
    [404, "NOT_FOUND"],
    [400, "BAD_REQUEST"],
    [500, "INTERNAL_SERVER_ERROR"],
  ])("maps an API %i to %s", async (status, code) => {
    feed.getPage.mockResolvedValue({ status, error: "refused" });

    const read = (await signedOutCaller()).getPage({
      limit: 20,
      scope: "project:project-draft",
    });

    await expect(read).rejects.toBeInstanceOf(TRPCError);
    await expect(read).rejects.toMatchObject({ code });
  });
  it("carries the API's Retry-After on a refused publish, for the composer", async () => {
    feed.publish.mockResolvedValue({
      status: 429,
      error: "Too many requests",
      retryAfterSeconds: 42,
    });
    currentSession.mockResolvedValue({
      expires: "2099-01-01T00:00:00Z",
      user: { id: "user-ada", role: "INDIVIDUAL" },
    });
    const caller = createCallerFactory(feedRouter)(
      await createTRPCContext({ headers: new Headers() }),
    );

    const refused = await caller
      .publish({ subjectKind: "NOTE", content: "hello", visibility: "PUBLIC" })
      .catch((error: unknown) => error);

    expect(refused).toBeInstanceOf(TRPCError);
    expect((refused as TRPCError).code).toBe("TOO_MANY_REQUESTS");
    expect(readRetryAfterSeconds(refused as TRPCError)).toBe(42);
  });
});
