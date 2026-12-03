// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import GuildsPage from "./page";
import { socialPostFor } from "~/lib/feed/list-social-test-support";

const social = vi.hoisted(() => ({
  items: [] as unknown[],
  failing: false,
}));
const state = vi.hoisted(() => ({
  guilds: {} as Record<string, unknown>,
}));

vi.mock("next/navigation", () => ({ usePathname: () => "/guilds" }));
vi.mock("next-auth/react", () => ({
  useSession: () => ({ data: null, status: "unauthenticated" }),
}));
// Network edge: the tRPC hooks. The page's own filter and list logic runs for real.
vi.mock("~/trpc/react", async () => {
  const { withListSocial } = await import(
    "~/lib/feed/list-social-test-support"
  );
  const idle = {
    data: undefined,
    error: null,
    isLoading: false,
    isPending: false,
    isError: false,
    refetch: () => Promise.resolve({}),
  };
  const mutation = { mutate: () => undefined, isPending: false };
  return {
    api: withListSocial(
      {
        useUtils: () => ({}),
        guild: {
          getAll: { useQuery: () => state.guilds },
          getMyInvitations: { useQuery: () => idle },
          respondToInvitation: { useMutation: () => mutation },
        },
      },
      social,
    ),
  };
});

const forgeGuild = {
  id: "guild-forge",
  slug: "forge",
  name: "Forge Guild",
  description: "Builders of small tools",
  specialties: "Web Development",
  isVerified: true,
  rating: 4.5,
  projectsCount: 3,
  reviewsCount: 2,
  logo: null,
  createdAt: "2026-11-01T00:00:00Z",
};

function loaded(items: unknown[]) {
  return {
    data: { items, totalCount: items.length },
    error: null,
    isLoading: false,
    isPending: false,
    isError: false,
    refetch: vi.fn(),
  };
}

beforeEach(() => {
  state.guilds = loaded([]);
  social.items = [];
  social.failing = false;
});
afterEach(cleanup);

describe("GuildsPage states", () => {
  it("shows a skeleton labelled for guilds while they load", () => {
    state.guilds = {
      data: undefined,
      error: null,
      isLoading: true,
      isPending: true,
      isError: false,
      refetch: vi.fn(),
    };
    render(<GuildsPage />);
    expect(screen.getByRole("status")).toHaveProperty(
      "textContent",
      "Loading guilds",
    );
  });

  it("shows the failure with Try again that refetches, and never the raw error text", () => {
    const refetch = vi.fn();
    state.guilds = {
      data: undefined,
      error: Object.assign(new Error("pool exhausted at 10.0.0.4"), {
        data: { code: "INTERNAL_SERVER_ERROR" },
      }),
      isLoading: false,
      isPending: false,
      isError: true,
      refetch,
    };
    render(<GuildsPage />);
    expect(screen.getByRole("alert")).toHaveProperty(
      "textContent",
      expect.stringContaining("Guilds didn't load"),
    );
    expect(document.body.textContent).not.toContain("pool exhausted");
    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    expect(refetch).toHaveBeenCalledTimes(1);
  });

  it("shows the empty state with one action when the platform has no guilds", () => {
    render(<GuildsPage />);
    const heading = screen.getByRole("heading", { name: "No guilds yet" });
    const emptyState = heading.closest<HTMLElement>("[data-variant]")!;
    expect(
      within(emptyState)
        .getByRole("link", { name: /Create guild/ })
        .getAttribute("href"),
    ).toBe("/guilds/create");
    expect(
      within(emptyState).queryAllByRole("link").length +
        within(emptyState).queryAllByRole("button").length,
    ).toBe(1);
  });

  it("offers Clear filters instead when a search hides every guild", () => {
    state.guilds = loaded([forgeGuild]);
    render(<GuildsPage />);
    fireEvent.change(screen.getByRole("textbox", { name: "Search guilds" }), {
      target: { value: "zzz-no-match" },
    });
    expect(
      screen.getByRole("heading", { name: "No matches" }).textContent,
    ).toBe("No matches");
    fireEvent.click(screen.getByRole("button", { name: "Clear filters" }));
    expect(
      screen.getByRole("textbox", { name: "Search guilds" }),
    ).toHaveProperty("value", "");
    expect(screen.getByRole("article")).toHaveProperty(
      "textContent",
      expect.stringContaining("Forge Guild"),
    );
  });

  it("lists the guilds the query returned, with one h1", () => {
    state.guilds = loaded([forgeGuild]);
    render(<GuildsPage />);
    expect(screen.getByRole("article")).toHaveProperty(
      "textContent",
      expect.stringContaining("Forge Guild"),
    );
    const headings = screen.getAllByRole("heading", { level: 1 });
    expect(headings).toHaveLength(1);
    expect(headings[0]).toHaveProperty("textContent", "Guilds");
  });

  it("renders each guild through the shared feed card with Open guild reachable", () => {
    state.guilds = loaded([forgeGuild]);
    render(<GuildsPage />);
    const card = screen.getByRole("article");
    expect(card.hasAttribute("data-feed-item-card")).toBe(true);
    expect(
      within(card)
        .getByRole("link", { name: "Open guild" })
        .getAttribute("href"),
    ).toBe("/guilds/forge");
  });
});

describe("GuildsPage: a row's feed post", () => {
  it("shows the stream card's likes and replies for an object with a post, and none without", () => {
    state.guilds = loaded([forgeGuild]);
    social.items = [socialPostFor("GUILD", "guild-forge")];
    render(<GuildsPage />);
    const article = screen.getByRole("article");
    expect(article.textContent).toMatch(/3\s*likes/);
    expect(article.textContent).toMatch(/2\s*repl/);
    cleanup();

    social.items = [];
    render(<GuildsPage />);
    const bare = screen.getByRole("article");
    expect(bare.textContent).not.toMatch(/\d\s*likes/);
    expect(within(bare).queryByRole("button", { name: /^Like/ })).toBeNull();
  });

  it("still draws the row, with no social controls, when the social read fails", () => {
    state.guilds = loaded([forgeGuild]);
    social.failing = true;
    render(<GuildsPage />);
    const article = screen.getByRole("article");
    expect(article.textContent).toContain("Forge Guild");
    expect(article.textContent).not.toMatch(/\d\s*likes/);
  });
});
