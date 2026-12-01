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
  users: {} as Record<string, unknown>,
  guildReads: 0,
}));

vi.mock("next/navigation", () => ({ usePathname: () => "/people" }));
vi.mock("next-auth/react", () => ({
  useSession: () => ({ data: null, status: "unauthenticated" }),
}));
// Network edge: the tRPC hooks. The page's own search, filter and list logic runs for real.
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
      guild: {
        getAll: {
          useQuery: () => {
            state.guildReads += 1;
            return idle;
          },
        },
      },
      user: {
        getAll: { useQuery: () => state.users },
        isFollowing: { useQuery: () => idle },
        follow: { useMutation: () => mutation },
        unfollow: { useMutation: () => mutation },
      },
    },
  };
});

function loaded(items: unknown[], totalCount = items.length) {
  return {
    data: { items, totalCount },
    error: null,
    isLoading: false,
    isPending: false,
    isError: false,
    refetch: vi.fn(),
  };
}

const member = (overrides: Record<string, unknown>) => ({
  id: "member-1",
  name: "Bea Okafor",
  image: null,
  bio: "Builds community batteries",
  location: "Flagstaff, AZ",
  userType: "INNOVATOR",
  verificationLevel: "ANONYMOUS",
  level: 3,
  tier: "BRONZE",
  totalXP: 120,
  createdAt: "2026-11-01T00:00:00Z",
  ...overrides,
});

const idleQuery = {
  data: undefined,
  error: null,
  isLoading: true,
  isPending: true,
  isError: false,
  refetch: vi.fn(),
};

beforeEach(() => {
  state.users = loaded([]);
  state.guildReads = 0;
});
afterEach(cleanup);

describe("PeoplePage lists members, not guilds", () => {
  it("opens on the member list, with no guild tab, guild card or guild read", () => {
    state.users = loaded([
      member({}),
      member({ id: "member-2", name: "Cy Haddad", bio: "Teaches welding" }),
    ]);
    render(<PeoplePage />);

    const list = screen.getByRole("list");
    expect(
      within(list)
        .getAllByRole("link", { name: /^Open .* profile$/ })
        .map((link) => link.getAttribute("href")),
    ).toEqual(["/dashboard/profile/member-1", "/dashboard/profile/member-2"]);
    expect(screen.getByText("Builds community batteries")).toBeTruthy();
    expect(screen.queryByRole("tab", { name: "Guilds" })).toBeNull();
    expect(screen.queryByText(/Create guild|Open guild/)).toBeNull();
    expect(state.guildReads).toBe(0);
  });

  it("shows an ordinary member as a name, place and words: no type badge, level or XP, and no email", () => {
    state.users = loaded([member({ email: "bea@example.test" })]);
    render(<PeoplePage />);

    const row = screen.getByRole("listitem");
    expect(within(row).getByText("Flagstaff, AZ")).toBeTruthy();
    expect(row.textContent).not.toMatch(/INNOVATOR|Level|XP|BRONZE/);
    expect(document.body.textContent).not.toContain("bea@example.test");
  });

  it("searches by name and brings the list back with Clear filters", () => {
    state.users = loaded([
      member({}),
      member({ id: "member-2", name: "Cy Haddad", bio: "Teaches welding" }),
    ]);
    render(<PeoplePage />);

    fireEvent.change(screen.getByRole("textbox", { name: "Search people" }), {
      target: { value: "haddad" },
    });
    expect(screen.getAllByRole("listitem")).toHaveLength(1);
    expect(screen.getByText("Cy Haddad")).toBeTruthy();

    fireEvent.change(screen.getByRole("textbox", { name: "Search people" }), {
      target: { value: "nobody" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Clear filters" }));
    expect(screen.getAllByRole("listitem")).toHaveLength(2);
  });

  it("says when the list is only the first page of a larger directory", () => {
    state.users = loaded([member({})], 160);
    render(<PeoplePage />);
    expect(screen.getByText("Showing the first 1 of 160 people.")).toBeTruthy();
  });
});

describe("PeoplePage states", () => {
  it("shows a skeleton labelled for people while they load", () => {
    state.users = idleQuery;
    render(<PeoplePage />);
    expect(screen.getByRole("status")).toHaveProperty(
      "textContent",
      "Loading people",
    );
  });

  it("shows the failure with Try again that refetches, and never the raw error text", () => {
    const refetch = vi.fn();
    state.users = {
      data: undefined,
      error: Object.assign(new Error("user index corrupt at shard 3"), {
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
      expect.stringContaining("People didn't load"),
    );
    expect(document.body.textContent).not.toContain("shard 3");
    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    expect(refetch).toHaveBeenCalledTimes(1);
  });

  it("shows the empty state with no action, because the directory has no create step", () => {
    render(<PeoplePage />);
    const heading = screen.getByRole("heading", { name: "No people yet" });
    const emptyState = heading.closest<HTMLElement>("[data-variant]")!;
    expect(
      within(emptyState).queryAllByRole("link").length +
        within(emptyState).queryAllByRole("button").length,
    ).toBe(0);
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
  });
});
