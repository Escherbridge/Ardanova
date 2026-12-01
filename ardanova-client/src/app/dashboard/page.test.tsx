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
// Ada: signed in, follows nothing. The session is the auth edge; everything past it is real.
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
const routers = {
  feed: (await import("~/server/api/routers/feed")).feedRouter,
  project: (await import("~/server/api/routers/project")).projectRouter,
  guild: (await import("~/server/api/routers/guild")).guildRouter,
  task: (await import("~/server/api/routers/task")).taskRouter,
  post: (await import("~/server/api/routers/post")).postRouter,
  azoaCustodialAccount: (
    await import("~/server/api/routers/azoa-custodial-account")
  ).azoaCustodialAccountRouter,
};
const router = createTRPCRouter(routers);

const barnRaising = {
  id: "project-barn",
  title: "Barn raising",
  slug: "barn-raising",
  summary: "A barn for the commons.",
  sectors: ["CONSTRUCTION"],
};
const seedLibrary = {
  id: "project-seeds",
  title: "Seed library",
  slug: "seed-library",
  summary: null,
  sectors: ["FOOD_BEVERAGE"],
};

/** Cy's barn, which Ada joined, as .NET `GET /api/projects/mine` lists it (ProjectMembershipDto). */
const adaProjectDto = {
  id: "project-barn",
  title: "Barn raising",
  slug: "barn-raising",
  summary: "A barn for the commons.",
  status: "PUBLISHED",
  categories: ["CONSTRUCTION"],
};

/** A guild Ada is a member of, as .NET `GET /api/guilds/mine` lists it (GuildMembershipDto). */
const framersGuildDto = {
  id: "guild-framers",
  name: "Timber framers",
  slug: "timber-framers",
};

/** .NET FeedCardDto JSON for a card Ada sees through discovery: not a member, not following. */
const discovered = (overrides: Partial<FeedKitCard>): FeedKitCard =>
  feedCardFixture({
    isDiscovery: true,
    reasons: [
      { kind: "Discovery", text: "Discovery", about: null, aboutId: null },
    ],
    ...overrides,
  });

const framing = discovered({
  id: "post-framing",
  body: "Framing the east wall Saturday, need two hands",
  project: barnRaising,
});
const seeds = discovered({
  id: "post-seeds",
  author: { id: "user-cy", name: "Cy Carpenter", image: null },
  body: "Saving seeds this spring",
  project: seedLibrary,
});
const roofVote = discovered({
  id: "post-roof-vote",
  postType: "PROPOSAL",
  body: "Proposal opened: roof material",
  bodyIsUserWritten: false,
  project: barnRaising,
});

/** The .NET `GET /api/feed`: pages by the opaque cursor it handed out. */
function feedPages(
  pages: Record<string, { items: FeedKitCard[]; nextCursor: string | null }>,
) {
  return (call: DotNetCall) => {
    const query = new URLSearchParams(call.search);
    // The rail's Needs-you read has nothing in these stories.
    if (query.get("view")) return { body: { items: [], nextCursor: null } };
    return { body: pages[query.get("cursor") ?? ""] };
  };
}

/** Every route Home reads for a person on no team and with no tasks; custody status is left unmodelled (503). */
function zeroFollowApi(overrides: DotNetRoutes): DotNetRoutes {
  return {
    "GET /api/projects/mine": () => ({ body: [] }),
    "GET /api/guilds/mine": () => ({ body: [] }),
    "GET /api/tasks/me": () => ({ body: [] }),
    "GET /api/feed/new-since": () => ({ body: { count: 0, capped: false } }),
    ...overrides,
  };
}

const renderedBodies = () =>
  screen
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

beforeEach(() => vi.stubGlobal("IntersectionObserver", undefined));
afterEach(async () => {
  cleanup();
  await settleRequests();
  vi.unstubAllGlobals();
});
afterAll(() => vi.unstubAllEnvs());

describe("Home is the feed (SR-03 plan §1)", () => {
  it("a zero-follow persona reads to the end, follows a project from its card, and the sector chip leads to its tag", async () => {
    const dotNet = fakeDotNetApi(
      zeroFollowApi({
        "GET /api/feed": feedPages({
          "": { items: [framing, seeds], nextCursor: "after-seeds" },
          "after-seeds": { items: [roofVote], nextCursor: null },
        }),
        "POST /api/projects/project-barn/follow": () => ({
          body: {
            id: "follow-1",
            projectId: "project-barn",
            userId: "user-ada",
            createdAt: "2026-11-01T10:00:00Z",
          },
        }),
      }),
    );
    vi.stubGlobal("fetch", dotNet.fetch);
    inUse = dotNet;
    renderOverRouter(<HomePage />, router, createTRPCContext);

    await screen.findByText("Saving seeds this spring");
    expect(renderedBodies()).toEqual([
      "Framing the east wall Saturday, need two hands",
      "Saving seeds this spring",
    ]);
    expect(screen.queryByRole("navigation", { name: "Sectors" })).toBeNull();

    fireEvent.click(screen.getByRole("button", { name: "Load more" }));
    await screen.findByText("Proposal opened: roof material");

    const sectors = screen.getByRole("navigation", { name: "Sectors" });
    expect(
      within(sectors)
        .getAllByRole("link")
        .map((chip) => chip.getAttribute("href")),
    ).toEqual(["/tag/construction", "/tag/food-beverage"]);
    expect(
      screen
        .getByRole("link", { name: "Start a project" })
        .getAttribute("href"),
    ).toBe("/projects/create");
    // A proposal is on screen, so its record notes are too (verbatim guard copy). Below lg the rail would follow an
    // endless stream, so the narrow layout's copy closes the stream; the lg rail keeps its own.
    const feed = screen.getByRole("feed");
    for (const note of [
      "Proposals remain proposals until the recorded process resolves them. Events are shown as scheduled, not as attendance or consent.",
      "Participation is not proof of ownership. Governance credentials, project utility, and economic rights remain separate, reviewable records.",
    ]) {
      const [narrow, rail] = screen.getAllByText(note);
      expect(narrow.closest(".lg\\:hidden")).not.toBeNull();
      expect(
        narrow.compareDocumentPosition(feed) & Node.DOCUMENT_POSITION_PRECEDING,
      ).toBe(Node.DOCUMENT_POSITION_PRECEDING);
      expect(rail.closest("aside")).not.toBeNull();
    }

    fireEvent.click(
      screen.getAllByRole("button", { name: "Follow Barn raising" })[0],
    );

    // Every Barn raising card flips together; Seed library is untouched.
    await waitFor(() =>
      expect(
        screen.getAllByRole("button", { name: "Following Barn raising" }),
      ).toHaveLength(2),
    );
    screen.getByRole("button", { name: "Follow Seed library" });
    await waitFor(() =>
      expect(
        dotNet.calls
          .filter((call) => call.method === "POST")
          .map((call) => call.path),
      ).toEqual(["/api/projects/project-barn/follow"]),
    );
    expect(
      dotNet.calls
        .filter(
          (call) =>
            call.path === "/api/feed" &&
            !new URLSearchParams(call.search).has("view"),
        )
        .map((call) => new URLSearchParams(call.search).get("scope")),
    ).toEqual(["home", "home"]);
  });

  it.each([
    {
      subject: "a project she joined",
      attach: "project:project-barn",
      name: "Barn raising",
      sent: { projectId: "project-barn" },
      card: { project: barnRaising },
    },
    {
      subject: "a guild she is in",
      attach: "guild:guild-framers",
      name: "Timber framers",
      sent: { guildId: "guild-framers" },
      card: {
        project: null,
        guild: { id: "guild-framers", name: "Timber framers", slug: "framers" },
      },
    },
  ])(
    "posts to $subject from the bare composer; the page refetches the first page and the server's card is what shows, first",
    async ({ attach, name, sent, card }) => {
      let published = false;
      const serverCard = discovered({
        id: "post-trusses",
        author: { id: "user-ada", name: "Ada Lovelace", image: null },
        body: "Roof trusses are up.",
        isDiscovery: false,
        viewer: { isMember: true, isFollowing: false, canClaim: false },
        ...card,
      });
      const dotNet = fakeDotNetApi(
        zeroFollowApi({
          "GET /api/projects/mine": () => ({ body: [adaProjectDto] }),
          "GET /api/guilds/mine": () => ({ body: [framersGuildDto] }),
          "GET /api/feed": (call) => ({
            body: {
              items: new URLSearchParams(call.search).get("view")
                ? []
                : published
                  ? [serverCard, seeds]
                  : [seeds],
              nextCursor: null,
            },
          }),
          "POST /api/feed/items": () => {
            published = true;
            return {
              body: {
                cardId: "post-trusses",
                outcome: "Created",
                subjectKind: "NOTE",
                subjectId: null,
                audience: "PUBLIC",
              },
            };
          },
        }),
      );
      vi.stubGlobal("fetch", dotNet.fetch);
      inUse = dotNet;
      renderOverRouter(<HomePage />, router, createTRPCContext);

      await screen.findByText("Saving seeds this spring");
      const composer = screen.getByRole("region", { name: "Post an update" });
      // The composer's own picker: no Home-side "Post to".
      fireEvent.click(
        within(composer).getByRole("button", { name: "Post an update" }),
      );
      await within(composer).findByRole("option", { name });
      fireEvent.change(within(composer).getByLabelText("Attach"), {
        target: { value: attach },
      });
      fireEvent.change(
        within(composer).getByRole("textbox", { name: "Your update" }),
        { target: { value: "Roof trusses are up." } },
      );
      fireEvent.click(
        within(composer).getByRole("button", { name: "Post update" }),
      );

      await waitFor(() =>
        expect(renderedBodies()).toEqual([
          "Roof trusses are up.",
          "Saving seeds this spring",
        ]),
      );
      const sentToApi = dotNet.calls.find(
        (call) => call.path === "/api/feed/items",
      );
      expect(sentToApi?.body).toEqual({
        subjectKind: "NOTE",
        content: "Roof trusses are up.",
        visibility: "PUBLIC",
        ...sent,
      });
      // Server cards only: the page asked the server for the first page again instead of building a card itself.
      expect(
        dotNet.calls.filter(
          (call) =>
            call.path === "/api/feed" &&
            !new URLSearchParams(call.search).has("view"),
        ),
      ).toHaveLength(2);
      // The new card was scrolled to and holds keyboard focus.
      const first = screen.getAllByRole("article")[0];
      await waitFor(() => expect(document.activeElement).toBe(first));
      // Her own team's card: the subject chip names it, and there is no Follow toggle.
      within(first).getByRole("link", { name });
      expect(
        within(first).queryByRole("button", { name: /^Follow/ }),
      ).toBeNull();
    },
  );
});
