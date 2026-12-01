// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import PeoplePage from "./page";

const state = vi.hoisted(() => ({
  guilds: {} as Record<string, unknown>,
  users: {} as Record<string, unknown>,
}));

vi.mock("next/navigation", () => ({ usePathname: () => "/people" }));
vi.mock("next-auth/react", () => ({
  useSession: () => ({ data: null, status: "unauthenticated" }),
}));
// Network edge: the tRPC hooks. The page's own section, search and list logic runs for real.
vi.mock("~/trpc/react", () => {
  const idle = {
    data: undefined,
    error: null,
    isLoading: false,
    isError: false,
    refetch: () => Promise.resolve({}),
  };
  const mutation = { mutate: () => undefined, isPending: false };
  return {
    api: {
      useUtils: () => ({
        user: {
          isFollowing: { invalidate: () => Promise.resolve() },
          getFollowCounts: { invalidate: () => Promise.resolve() },
        },
      }),
      guild: { getAll: { useQuery: () => state.guilds } },
      user: {
        getAll: { useQuery: () => state.users },
        isFollowing: { useQuery: () => idle },
        follow: { useMutation: () => mutation },
        unfollow: { useMutation: () => mutation },
      },
    },
  };
});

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

const idleQuery = {
  data: undefined,
  error: null,
  isLoading: true,
  isPending: true,
  isError: false,
  refetch: vi.fn(),
};

beforeEach(() => {
  state.guilds = loaded([]);
  state.users = loaded([]);
});
afterEach(cleanup);

describe("PeoplePage states", () => {
  it("shows a skeleton labelled for guilds while they load", () => {
    state.guilds = idleQuery;
    render(<PeoplePage />);
    expect(screen.getByRole("status")).toHaveProperty(
      "textContent",
      "Loading guilds",
    );
  });

  it("shows the guilds failure with Try again that refetches, and never the raw error text", () => {
    const refetch = vi.fn();
    state.guilds = {
      data: undefined,
      error: Object.assign(new Error("guild index corrupt at shard 3"), {
        data: { code: "INTERNAL_SERVER_ERROR" },
      }),
      isLoading: false,
      isPending: false,
      isError: true,
      refetch,
    };
    render(<PeoplePage />);
    expect(screen.getByRole("alert")).toHaveProperty(
      "textContent",
      expect.stringContaining("Guilds didn't load"),
    );
    expect(document.body.textContent).not.toContain("shard 3");
    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    expect(refetch).toHaveBeenCalledTimes(1);
  });

  it("shows the guilds empty state with one action when none exist", () => {
    render(<PeoplePage />);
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

  it("shows the people empty state with no action, because the directory has no create step", () => {
    render(<PeoplePage />);
    fireEvent.click(screen.getByRole("tab", { name: "People" }));
    const heading = screen.getByRole("heading", { name: "No people yet" });
    const emptyState = heading.closest<HTMLElement>("[data-variant]")!;
    expect(
      within(emptyState).queryAllByRole("link").length +
        within(emptyState).queryAllByRole("button").length,
    ).toBe(0);
  });

  it("keeps one h1 across both sections", () => {
    render(<PeoplePage />);
    const headings = screen.getAllByRole("heading", { level: 1 });
    expect(headings).toHaveLength(1);
    expect(headings[0]).toHaveProperty("textContent", "People");
  });
});
