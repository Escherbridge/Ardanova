// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import {
  afterAll,
  afterEach,
  beforeEach,
  describe,
  expect,
  it,
  vi,
} from "vitest";

import {
  IN_PROCESS_SERVER_ENV,
  fakeDotNetApi,
  renderOverRouter,
  type DotNetCall,
  type DotNetRoutes,
} from "~/components/notifications/dotnet-test-edge";
import { feedCardFixture } from "~/lib/feed/card-fixture";
import type { FeedKitCard } from "~/lib/feed/types";

import HomePage from "./page";

vi.mock("server-only", () => ({}));
vi.mock("~/server/auth", () => ({
  auth: async () => ({
    expires: "2099-01-01T00:00:00Z",
    user: { id: "user-ada", role: "INDIVIDUAL" },
  }),
}));
vi.mock("next-auth/react", () => ({
  useSession: () => ({
    status: "authenticated",
    data: {
      expires: "2099-01-01T00:00:00Z",
      user: { id: "user-ada", name: "Ada Lovelace", image: null },
    },
  }),
}));

for (const [name, value] of Object.entries(IN_PROCESS_SERVER_ENV)) {
  vi.stubEnv(name, value);
}
const { createTRPCContext, createTRPCRouter } = await import(
  "~/server/api/trpc"
);
const router = createTRPCRouter({
  feed: (await import("~/server/api/routers/feed")).feedRouter,
  project: (await import("~/server/api/routers/project")).projectRouter,
  guild: (await import("~/server/api/routers/guild")).guildRouter,
  task: (await import("~/server/api/routers/task")).taskRouter,
  post: (await import("~/server/api/routers/post")).postRouter,
  azoaCustodialAccount: (
    await import("~/server/api/routers/azoa-custodial-account")
  ).azoaCustodialAccountRouter,
});

const card = (id: string, body: string): FeedKitCard =>
  feedCardFixture({ id, body, isDiscovery: true });

const first = card("card-first", "First card");
const second = card("card-second", "Second card");
const moved = card("card-moved", "A card that moved to the top");

type Page = {
  items: FeedKitCard[];
  nextCursor: string | null;
  /** The instant the server pinned this scroll to. */
  asOf?: string;
};

const PINNED_AT = "2026-12-01T10:00:00Z";

const search = (call: DotNetCall) => new URLSearchParams(call.search);

/** Every route Home reads for a person on no team; `feedFor` answers `GET /api/feed` by its query. */
function renderHome({
  feedFor,
  rail = { items: [], nextCursor: null },
  newSince = () => ({ count: 0, capped: false }),
  extra = {},
}: {
  feedFor: (query: URLSearchParams) => Page;
  /** What the rail's Needs-you read (the three-card page) gets. */
  rail?: Page;
  newSince?: (query: URLSearchParams) => { count: number; capped: boolean };
  extra?: DotNetRoutes;
}) {
  const dotNet = fakeDotNetApi({
    "GET /api/projects/mine": () => ({ body: [] }),
    "GET /api/guilds/mine": () => ({ body: [] }),
    "GET /api/tasks/me": () => ({ body: [] }),
    "GET /api/feed": (call) => ({
      body: search(call).get("limit") === "3" ? rail : feedFor(search(call)),
    }),
    "GET /api/feed/new-since": (call) => ({ body: newSince(search(call)) }),
    ...extra,
  });
  vi.stubGlobal("fetch", dotNet.fetch);
  inUse = dotNet;
  renderOverRouter(<HomePage />, router, createTRPCContext);
  return dotNet;
}

/** The stream's own reads: the rail's Needs-you read carries `view=needs-you` too, so tests name what they mean. */
const streamReads = (dotNet: ReturnType<typeof renderHome>) =>
  dotNet.calls
    .filter((call) => call.path === "/api/feed")
    .map((call) => search(call))
    .filter((query) => query.get("limit") === "20");

// The stream's own articles: the rail's compact cards are articles too.
const bodies = () =>
  within(screen.getByRole("feed"))
    .getAllByRole("article")
    .map(
      (article) =>
        document.getElementById(article.getAttribute("aria-describedby") ?? "")
          ?.textContent,
    );

/** The fake API whose test is running; its requests are allowed to finish before the next test stubs `fetch`. */
let inUse: { calls: unknown[] } | null = null;
async function settleRequests() {
  // An unmounted page can still have procedures on their way to `fetch`; wait until no new call has appeared.
  for (let seen = -1; inUse && inUse.calls.length !== seen; ) {
    seen = inUse.calls.length;
    await new Promise<void>((resolve) => setTimeout(resolve, 20));
  }
  inUse = null;
}

beforeEach(() => {
  vi.stubGlobal("IntersectionObserver", undefined);
  window.history.replaceState(null, "", "/dashboard");
});
afterEach(async () => {
  cleanup();
  await settleRequests();
  vi.unstubAllGlobals();
});
afterAll(() => vi.unstubAllEnvs());

describe("Home views and filters", () => {
  it("a view and a kind each start a new cursor, live in the URL, and survive a reload", async () => {
    const dotNet = renderHome({
      feedFor: (query) =>
        query.get("cursor")
          ? { items: [second], nextCursor: null }
          : { items: [first], nextCursor: "after-first" },
    });
    await screen.findByText("First card");
    fireEvent.click(screen.getByRole("button", { name: "Load more" }));
    await screen.findByText("Second card");
    expect(streamReads(dotNet).map((query) => query.get("cursor"))).toEqual([
      null,
      "after-first",
    ]);

    const views = screen.getByRole("navigation", { name: "Feed views" });
    expect(
      within(views)
        .getByRole("link", { name: "All" })
        .getAttribute("aria-current"),
    ).toBe("page");
    fireEvent.click(within(views).getByRole("link", { name: "Needs you" }));

    await waitFor(() =>
      expect(
        streamReads(dotNet).some((query) => query.get("view") === "needs-you"),
      ).toBe(true),
    );
    expect(window.location.search).toBe("?view=needs-you");
    expect(
      within(views)
        .getByRole("link", { name: "Needs you" })
        .getAttribute("aria-current"),
    ).toBe("page");
    expect(
      within(views)
        .getByRole("link", { name: "All" })
        .getAttribute("aria-current"),
    ).toBeNull();
    // Never the old cursor against a new view (the API answers that with a 400).
    const needsYouReads = streamReads(dotNet).filter(
      (query) => query.get("view") === "needs-you",
    );
    expect(needsYouReads.map((query) => query.get("cursor"))).toEqual([null]);

    fireEvent.click(screen.getByRole("button", { name: "Filters" }));
    fireEvent.click(screen.getByRole("button", { name: "Projects" }));
    await waitFor(() =>
      expect(
        streamReads(dotNet).some((query) => query.get("kinds") === "PROJECT"),
      ).toBe(true),
    );
    expect(window.location.search).toBe("?view=needs-you&kinds=PROJECT");
    expect(
      screen
        .getByRole("button", { name: "Projects" })
        .getAttribute("aria-pressed"),
    ).toBe("true");
  });

  it("opens on the view and kinds the URL names", async () => {
    window.history.replaceState(
      null,
      "",
      "/dashboard?view=mine&kinds=TASK,EVENT",
    );
    const dotNet = renderHome({
      feedFor: () => ({ items: [first], nextCursor: null }),
    });
    await screen.findByText("First card");

    expect(
      screen.getByRole("link", { name: "Mine" }).getAttribute("aria-current"),
    ).toBe("page");
    expect(
      screen
        .getByRole("button", { name: "Tasks" })
        .getAttribute("aria-pressed"),
    ).toBe("true");
    expect(
      screen
        .getByRole("button", { name: "Events" })
        .getAttribute("aria-pressed"),
    ).toBe("true");
    expect(
      streamReads(dotNet).map((query) => [
        query.get("view"),
        query.get("kinds"),
      ]),
    ).toEqual([["mine", "TASK,EVENT"]]);
  });

  it("an empty All view invites a post and the button focuses the composer", async () => {
    renderHome({ feedFor: () => ({ items: [], nextCursor: null }) });

    const empty = await screen.findByRole("heading", { name: "No posts yet" });
    fireEvent.click(
      within(empty.parentElement!).getByRole("button", {
        name: "Post an update",
      }),
    );

    const group = await screen.findByRole("radiogroup", {
      name: "What are you posting",
    });
    await waitFor(() =>
      expect(document.activeElement).toBe(
        within(group).getByRole("radio", { name: "Update" }),
      ),
    );
  });

  it("an empty Needs-you view says so, and a filter that empties the feed offers to clear itself", async () => {
    window.history.replaceState(null, "", "/dashboard?view=needs-you");
    renderHome({ feedFor: () => ({ items: [], nextCursor: null }) });
    await screen.findByRole("heading", { name: "Nothing needs you" });
    expect(screen.queryByRole("button", { name: "Clear filter" })).toBeNull();

    fireEvent.click(screen.getByRole("button", { name: "Filters" }));
    fireEvent.click(screen.getByRole("button", { name: "Projects" }));
    await screen.findByRole("heading", { name: "No projects here" });
    fireEvent.click(screen.getByRole("button", { name: "Clear filter" }));
    await screen.findByRole("heading", { name: "Nothing needs you" });
    expect(window.location.search).toBe("?view=needs-you");
  });

  it("the rail's Your work is the top of the Needs-you view", async () => {
    renderHome({
      feedFor: () => ({ items: [first], nextCursor: null }),
      rail: { items: [moved], nextCursor: null },
    });
    const rail = await screen.findByRole("complementary", {
      name: "Your work and records",
    });
    await within(rail).findByText("A card that moved to the top");
  });
});

describe("Home's N updated pill", () => {
  it("appears when cards moved, refetches from the top on click and hands focus to the first card", async () => {
    let reads = 0;
    let waiting = 3;
    const dotNet = renderHome({
      feedFor: (query) => {
        if (query.get("view")) return { items: [moved], nextCursor: null };
        reads += 1;
        return reads === 1
          ? {
              items: [first, second],
              nextCursor: "after-second",
              asOf: PINNED_AT,
            }
          : {
              items: [moved, first],
              nextCursor: "after-first",
              asOf: PINNED_AT,
            };
      },
      newSince: () => ({ count: waiting, capped: false }),
    });
    await screen.findByText("First card");

    const pill = await screen.findByRole("button", { name: "3 updated" });
    // The count is measured from the instant the server pinned the page to, not from this clock.
    const asked = dotNet.calls.find(
      (call) => call.path === "/api/feed/new-since",
    );
    expect(search(asked!).get("asOf")).toBe(PINNED_AT);

    waiting = 0;
    fireEvent.click(pill);

    await waitFor(() =>
      expect(bodies()).toEqual(["A card that moved to the top", "First card"]),
    );
    expect(streamReads(dotNet).map((query) => query.get("cursor"))).toEqual([
      null,
      null,
    ]);
    await waitFor(() =>
      expect(document.activeElement).toBe(screen.getAllByRole("article")[0]),
    );
    await waitFor(() =>
      expect(screen.queryByRole("button", { name: /updated$/ })).toBeNull(),
    );
  });

  it("reads 99+ when the API stopped counting", async () => {
    renderHome({
      feedFor: () => ({ items: [first], nextCursor: null, asOf: PINNED_AT }),
      newSince: () => ({ count: 99, capped: true }),
    });
    await screen.findByRole("button", { name: "99+ updated" });
  });

  it("counts from a UTC pin that arrives without its Z", async () => {
    const dotNet = renderHome({
      feedFor: () => ({
        items: [first],
        nextCursor: null,
        asOf: "2026-12-01T10:00:00",
      }),
      newSince: () => ({ count: 2, capped: false }),
    });
    await screen.findByRole("button", { name: "2 updated" });
    const asked = dotNet.calls.find(
      (call) => call.path === "/api/feed/new-since",
    );
    expect(search(asked!).get("asOf")).toBe("2026-12-01T10:00:00Z");
  });

  it("asks for no count, and shows no pill, when the API sent no pin", async () => {
    const dotNet = renderHome({
      feedFor: () => ({ items: [first], nextCursor: null }),
      newSince: () => ({ count: 5, capped: false }),
    });
    await screen.findByText("First card");
    expect(screen.queryByRole("button", { name: /updated$/ })).toBeNull();
    expect(
      dotNet.calls.some((call) => call.path === "/api/feed/new-since"),
    ).toBe(false);
  });
});
