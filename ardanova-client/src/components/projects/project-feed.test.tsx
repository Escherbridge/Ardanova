// @vitest-environment jsdom
import { fireEvent, screen, waitFor } from "@testing-library/react";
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
} from "~/components/notifications/dotnet-test-edge";

import { ProjectFeedTab } from "./project-feed";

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
  feed: (await import("~/server/api/routers/feed")).feedRouter,
  project: (await import("~/server/api/routers/project")).projectRouter,
  guild: (await import("~/server/api/routers/guild")).guildRouter,
});

const follow = {
  following: undefined,
  pending: false,
  toggleFromHeader: () => Promise.resolve(),
  toggleFromCard: () => Promise.resolve(),
};

function renderTab() {
  vi.stubGlobal("IntersectionObserver", undefined);
  const dotNet = fakeDotNetApi({
    "GET /api/feed": () => ({ body: { items: [], nextCursor: null } }),
  });
  vi.stubGlobal("fetch", dotNet.fetch);
  renderOverRouter(
    <ProjectFeedTab
      projectId="project-p"
      author={null}
      canPost={false}
      follow={follow}
    />,
    router,
    createTRPCContext,
  );
  return dotNet;
}

beforeEach(() => window.history.replaceState(null, "", "/projects/barn"));
afterEach(() => vi.unstubAllGlobals());
afterAll(() => vi.unstubAllEnvs());

describe("the project Feed tab takes the same kind filter as Home", () => {
  it("a kind pick reaches this project feed read, and an empty cut offers to clear itself", async () => {
    const dotNet = renderTab();

    fireEvent.click(await screen.findByRole("button", { name: "Filters" }));
    fireEvent.click(screen.getByRole("button", { name: "Tasks" }));
    await screen.findByRole("heading", { name: "No tasks here" });
    const reads = dotNet.calls
      .filter((call) => call.path === "/api/feed")
      .map((call) => new URLSearchParams(call.search));
    expect(
      reads.some(
        (query) =>
          query.get("scope") === "project:project-p" &&
          query.get("kinds") === "TASK",
      ),
    ).toBe(true);

    fireEvent.click(screen.getByRole("button", { name: "Clear filter" }));
    await waitFor(() => expect(window.location.search).toBe(""));
  });

  it("opens on the kinds the URL names and Back restores the cut before it", async () => {
    window.history.replaceState(null, "", "/projects/barn?kinds=TASK,EVENT");
    renderTab();

    const pressed = (name: string) =>
      screen.getByRole("button", { name }).getAttribute("aria-pressed");
    await screen.findByRole("button", { name: "Tasks" });
    expect(pressed("Tasks")).toBe("true");
    expect(pressed("Events")).toBe("true");

    fireEvent.click(screen.getByRole("button", { name: "Tasks" }));
    await waitFor(() => expect(window.location.search).toBe("?kinds=EVENT"));
    expect(pressed("Tasks")).toBe("false");

    window.history.back();
    await waitFor(() => expect(pressed("Tasks")).toBe("true"));
  });
});
