// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { afterAll, afterEach, describe, expect, it, vi } from "vitest";

import {
  IN_PROCESS_SERVER_ENV,
  fakeDotNetApi,
  renderOverRouter,
  type DotNetRoutes,
} from "~/components/notifications/dotnet-test-edge";

import { MarketView } from "./market-view";
import { marketPageFixture, marketRowFixture } from "./row-fixture";

vi.mock("server-only", () => ({}));
vi.mock("~/server/auth", () => ({
  auth: async () => ({
    expires: "2099-01-01T00:00:00Z",
    user: { id: "user-ada", role: "INDIVIDUAL" },
  }),
}));

for (const [name, value] of Object.entries(IN_PROCESS_SERVER_ENV)) {
  vi.stubEnv(name, value);
}
const { createTRPCContext, createTRPCRouter } = await import(
  "~/server/api/trpc"
);
const router = createTRPCRouter({
  market: (await import("~/server/api/routers/market")).marketRouter,
});

const barn = marketRowFixture({
  yourQuote: {
    currencyCode: "ARDA",
    perUnit: 0.5,
    quotedAt: "2026-11-30T03:00:00Z",
    expiresAt: "2026-11-30T03:10:00Z",
  },
});
const seeds = marketRowFixture({
  project: {
    id: "project-seeds",
    name: "Seed library",
    slug: "seed-library",
    categories: ["AGRICULTURE"],
    stage: "IN_PROGRESS",
  },
  token: {
    symbol: "SEED",
    totalSupply: 500,
    allocated: null,
    remaining: null,
  },
  funding: {
    raised: 0,
    offerPerUnit: null,
    target: null,
    percent: null,
    lastMark: null,
    lastMarkAt: null,
    markChange7d: null,
    markHistory: [],
  },
  holders: 0,
  amountsWithheld: true,
  activity: {
    lastEventType: null,
    lastEventAt: null,
    events24h: 0,
    events7d: 0,
  },
});

function market(
  answer: DotNetRoutes[string],
  economy: unknown = "live",
): DotNetRoutes {
  return {
    "GET /api/market/projects": answer,
    "GET /health": () => ({ body: { economy } }),
  };
}

function render(routes: DotNetRoutes) {
  const dotNet = fakeDotNetApi(routes);
  vi.stubGlobal("fetch", dotNet.fetch);
  renderOverRouter(<MarketView />, router, createTRPCContext);
  return dotNet;
}

const bodyRows = () => screen.getAllByRole("article");

afterEach(() => {
  cleanup();
  window.history.replaceState(null, "", "/");
  vi.unstubAllGlobals();
});
afterAll(() => vi.unstubAllEnvs());

describe("Market view", () => {
  it("lists each token with what exists, calls a missing price unavailable, and shows only the viewer’s own quote, labelled as theirs", async () => {
    render(market(() => ({ body: marketPageFixture([barn, seeds]) })));

    await screen.findByRole("link", { name: "Barn raising" });
    await screen.findByText("Live economy");

    const [barnRow, seedsRow] = bodyRows() as [HTMLElement, HTMLElement];
    const funded = within(barnRow);
    expect(
      funded.getByRole("link", { name: "Barn raising" }).getAttribute("href"),
    ).toBe("/projects/barn-raising?tab=funding");
    expect(funded.getByText("BARN")).toBeTruthy();
    expect(funded.getByText("350 of 1,000 units left")).toBeTruthy();
    expect(funded.getByText("50%")).toBeTruthy();
    expect(funded.getByText("$5,000 of $10,000")).toBeTruthy();
    expect(funded.getByText("+25 points in 7 d")).toBeTruthy();
    expect(funded.getByRole("img", { name: /25%, then 50%/ })).toBeTruthy();
    expect(funded.getByText("Offer $20 per unit")).toBeTruthy();
    expect(funded.getByText(/^Your last quote 0.5 ARDA per unit/)).toBeTruthy();

    const unfunded = within(seedsRow);
    // Said once, plainly: no "Withheld" label and no second line repeating the reason.
    expect(unfunded.queryByText("Withheld")).toBeNull();
    expect(unfunded.getAllByText("Fewer than 3 holders")).toHaveLength(1);
    expect(unfunded.getByText("500 units in all")).toBeTruthy();
    expect(unfunded.getByText("No activity yet")).toBeTruthy();
    expect(unfunded.getByText("Unavailable")).toBeTruthy();
    expect(unfunded.queryByText(/quote/i)).toBeNull();
    expect(unfunded.queryByRole("img")).toBeNull();

    expect(
      screen.getByText(
        "No trades yet, so price, volume and change are unavailable.",
      ),
    ).toBeTruthy();
  });

  it("says payments are unavailable, with no test or practice wording, when the economy is not live", async () => {
    render(market(() => ({ body: marketPageFixture([barn]) }), "testnet"));

    expect(
      await screen.findByText("Payments are temporarily unavailable."),
    ).toBeTruthy();
    expect(
      screen.queryByText(/Test network|Practice economy|Live economy/),
    ).toBeNull();
  });

  it("sorts from the toolbar, keeps the choice in the URL, and pages with the cursor the API issued", async () => {
    const dotNet = render(
      market((call) => {
        const search = new URLSearchParams(call.search);
        if (search.get("cursor") === "after-barn")
          return { body: marketPageFixture([seeds]) };
        return { body: marketPageFixture([barn], "after-barn") };
      }),
    );

    await screen.findByRole("link", { name: "Barn raising" });
    fireEvent.click(screen.getByRole("button", { name: "Filters" }));
    fireEvent.change(screen.getByLabelText("Sort by"), {
      target: { value: "holders" },
    });
    expect(window.location.search).toBe("?msort=holders");
    await waitFor(() =>
      expect(
        dotNet.calls.some(
          (call) => new URLSearchParams(call.search).get("sort") === "holders",
        ),
      ).toBe(true),
    );

    fireEvent.click(await screen.findByRole("button", { name: "Load more" }));
    await screen.findByRole("link", { name: "Seed library" });
    const paged = dotNet.calls.find(
      (call) => new URLSearchParams(call.search).get("cursor") === "after-barn",
    );
    expect(new URLSearchParams(paged?.search).get("sort")).toBe("holders");
    expect(bodyRows()).toHaveLength(2);
  });

  it("says why it is empty: filters that match nothing, or a platform with no tokens yet", async () => {
    const dotNet = render(market(() => ({ body: marketPageFixture([]) })));

    expect(await screen.findByText("No market data yet")).toBeTruthy();

    fireEvent.click(screen.getByRole("button", { name: "Filters" }));
    fireEvent.change(screen.getByLabelText("Stage"), {
      target: { value: "COMPLETED" },
    });
    expect(
      await screen.findByText("Nothing matches these filters"),
    ).toBeTruthy();
    // The toolbar's Clear all is the only clear button; the empty state adds none.
    expect(screen.getAllByRole("button", { name: "Clear all" })).toHaveLength(
      1,
    );

    fireEvent.click(screen.getByRole("button", { name: "Clear all" }));
    expect(await screen.findByText("No market data yet")).toBeTruthy();
    // Let the refetch the clear started finish, so it cannot reach the next test's fetch stub.
    await waitFor(() =>
      expect(
        dotNet.calls.filter((call) => call.path === "/api/market/projects"),
      ).toHaveLength(3),
    );
    await new Promise((resolve) => setTimeout(resolve, 50));
  });

  it("shows a loading state, then an honest error with a retry that recovers", async () => {
    let answers = 0;
    let release: () => void = () => undefined;
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    render(
      market(async () => {
        answers += 1;
        if (answers === 1) {
          await gate;
          return { status: 503, body: { error: "backend unavailable" } };
        }
        return { body: marketPageFixture([barn]) };
      }),
    );

    expect((await screen.findByRole("status")).textContent).toContain(
      "Loading",
    );
    release();

    const alert = await screen.findByRole("alert");
    expect(within(alert).getByText("The market didn't load")).toBeTruthy();
    expect(alert.textContent).not.toContain("backend unavailable");

    fireEvent.click(within(alert).getByRole("button", { name: "Retry" }));
    expect(
      await screen.findByRole("link", { name: "Barn raising" }),
    ).toBeTruthy();
    expect(screen.queryByRole("alert")).toBeNull();
  });
});
