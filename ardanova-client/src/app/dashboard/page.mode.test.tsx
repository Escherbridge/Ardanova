// @vitest-environment jsdom
import { fireEvent, screen, waitFor, within } from "@testing-library/react";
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
  marketPageFixture,
  marketRowFixture,
} from "~/components/market/row-fixture";
import {
  IN_PROCESS_SERVER_ENV,
  fakeDotNetApi,
  renderOverRouter,
} from "~/components/notifications/dotnet-test-edge";
import { feedCardFixture } from "~/lib/feed/card-fixture";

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
  market: (await import("~/server/api/routers/market")).marketRouter,
});

const framing = feedCardFixture({
  id: "post-framing",
  body: "Framing the east wall Saturday, need two hands",
  isDiscovery: true,
});

function renderHome() {
  const dotNet = fakeDotNetApi({
    "GET /api/projects/mine": () => ({ body: [] }),
    "GET /api/guilds/mine": () => ({ body: [] }),
    "GET /api/tasks/me": () => ({ body: [] }),
    "GET /api/feed": (call) => ({
      body: {
        items: new URLSearchParams(call.search).get("view") ? [] : [framing],
        nextCursor: null,
      },
    }),
    "GET /api/market/projects": () => ({
      body: marketPageFixture([marketRowFixture()]),
    }),
    "GET /health": () => ({ body: { economy: "simulated" } }),
  });
  vi.stubGlobal("fetch", dotNet.fetch);
  renderOverRouter(<HomePage />, router, createTRPCContext);
  return dotNet;
}

const modeTab = (name: "Feed" | "Market") => screen.getByRole("tab", { name });
const streamReads = (dotNet: ReturnType<typeof renderHome>) =>
  dotNet.calls.filter(
    (call) =>
      call.path === "/api/feed" &&
      !new URLSearchParams(call.search).has("view"),
  );
const marketCalls = (dotNet: ReturnType<typeof renderHome>) =>
  dotNet.calls.filter((call) => call.path === "/api/market/projects");

beforeEach(() => {
  vi.stubGlobal("IntersectionObserver", undefined);
  window.localStorage.clear();
  window.history.replaceState(null, "", "/dashboard");
});
afterEach(() => vi.unstubAllGlobals());
afterAll(() => vi.unstubAllEnvs());

describe("Home's Feed | Market switch", () => {
  it("swaps the main column and the rail in place, keeps the feed's state, and writes the choice into the URL", async () => {
    const dotNet = renderHome();
    await screen.findByText("Framing the east wall Saturday, need two hands");
    expect(modeTab("Feed").getAttribute("aria-selected")).toBe("true");
    expect(marketCalls(dotNet)).toHaveLength(0);
    const feedReads = streamReads(dotNet).length;

    fireEvent.click(modeTab("Market"));

    const market = await screen.findByRole("region", { name: "Market" });
    const barn = await within(market).findByRole("link", {
      name: "Barn raising",
    });
    expect(window.location.search).toBe("?mode=market");
    expect(modeTab("Market").getAttribute("aria-selected")).toBe("true");
    expect(screen.queryByRole("region", { name: "Post an update" })).toBeNull();
    expect(screen.queryByRole("feed")).toBeNull();
    const rail = screen.getByRole("complementary", { name: "Market movers" });
    expect(within(rail).getByText("Movers and milestones")).toBeTruthy();
    // Barn gained marks and has a milestone, so it leads both rail lists.
    expect(
      within(rail).getAllByRole("link", { name: /Barn raising/ }),
    ).toHaveLength(2);
    expect(barn.getAttribute("href")).toBe(
      "/projects/barn-raising?tab=funding",
    );

    fireEvent.click(modeTab("Feed"));

    expect(window.location.search).toBe("?mode=feed");
    expect(screen.getByRole("region", { name: "Post an update" })).toBeTruthy();
    expect(
      screen.getByRole("complementary", { name: "Your work and records" }),
    ).toBeTruthy();
    // Nothing refetched: the stream and the market both stayed mounted.
    expect(streamReads(dotNet)).toHaveLength(feedReads);
  });

  it("opens in the mode the URL names, and the URL beats the choice remembered on this browser", async () => {
    window.localStorage.setItem("ardanova.home.mode", "market");
    window.history.replaceState(null, "", "/dashboard?mode=feed");
    renderHome();

    await screen.findByText("Framing the east wall Saturday, need two hands");
    expect(modeTab("Feed").getAttribute("aria-selected")).toBe("true");
    expect(window.location.search).toBe("?mode=feed");
  });

  it("restores the remembered mode when the URL names none, and a market link opens the market", async () => {
    window.localStorage.setItem("ardanova.home.mode", "market");
    renderHome();

    await screen.findByRole("region", { name: "Market" });
    expect(modeTab("Market").getAttribute("aria-selected")).toBe("true");
    expect(window.location.search).toBe("?mode=market");
  });

  it("is operable from the keyboard and follows the back button", async () => {
    renderHome();
    await screen.findByText("Framing the east wall Saturday, need two hands");

    modeTab("Feed").focus();
    fireEvent.keyDown(modeTab("Feed"), { key: "ArrowRight" });

    await screen.findByRole("region", { name: "Market" });
    expect(modeTab("Market").getAttribute("aria-selected")).toBe("true");
    expect(document.activeElement).toBe(modeTab("Market"));
    expect(modeTab("Feed").getAttribute("tabindex")).toBe("-1");

    window.history.back();

    await waitFor(() =>
      expect(modeTab("Feed").getAttribute("aria-selected")).toBe("true"),
    );
    expect(screen.getByRole("region", { name: "Post an update" })).toBeTruthy();
  });

  it("warms the market's first page when the other tab is focused, before it is chosen", async () => {
    const dotNet = renderHome();
    await screen.findByText("Framing the east wall Saturday, need two hands");

    fireEvent.focus(modeTab("Market"));

    await waitFor(() => expect(marketCalls(dotNet).length).toBeGreaterThan(0));
    expect(modeTab("Feed").getAttribute("aria-selected")).toBe("true");
    expect(screen.queryByRole("region", { name: "Market" })).toBeNull();
  });
});
