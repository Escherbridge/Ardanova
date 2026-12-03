// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { waitFor } from "@testing-library/react";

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
  window.history.replaceState(null, "", "/people");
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
    // Each member is the stream's member card, with View profile as its one primary action.
    expect(
      [...list.querySelectorAll("[data-primary-action]")].map((action) => [
        action.textContent,
        action.getAttribute("href"),
      ]),
    ).toEqual([
      ["View profile", "/dashboard/profile/member-1"],
      ["View profile", "/dashboard/profile/member-2"],
    ]);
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

  it("searches by name and brings the list back with the one Clear all", () => {
    state.users = loaded([
      member({}),
      member({ id: "member-2", name: "Cy Haddad", bio: "Teaches welding" }),
    ]);
    render(<PeoplePage />);

    fireEvent.change(screen.getByRole("searchbox", { name: "Search people" }), {
      target: { value: "haddad" },
    });
    expect(screen.getAllByRole("listitem")).toHaveLength(1);
    expect(screen.getByText("Cy Haddad")).toBeTruthy();

    fireEvent.change(screen.getByRole("searchbox", { name: "Search people" }), {
      target: { value: "nobody" },
    });
    // Nothing matches: the empty state names the filters and the toolbar's Clear all is the only way out.
    screen.getByRole("heading", { name: "Nothing matches these filters" });
    expect(screen.getAllByRole("button", { name: "Clear all" })).toHaveLength(
      1,
    );
    fireEvent.click(screen.getByRole("button", { name: "Clear all" }));
    expect(screen.getAllByRole("listitem")).toHaveLength(2);
    expect(window.location.search).toBe("");
  });

  it("says when the list is only the first page of a larger directory", () => {
    state.users = loaded([member({})], 160);
    render(<PeoplePage />);
    expect(screen.getByText("Showing the first 1 of 160 people.")).toBeTruthy();
  });
});

describe("PeoplePage filters live in the URL", () => {
  const directory = () =>
    loaded([
      member({}),
      member({ id: "member-2", name: "Cy Haddad", verificationLevel: "EMAIL" }),
      member({ id: "member-3", name: "Dee Ngata", verificationLevel: "EMAIL" }),
    ]);
  const chooseShow = (value: string) => {
    if (!screen.queryByLabelText("Show")) {
      fireEvent.click(screen.getByRole("button", { name: "Filters" }));
    }
    fireEvent.change(screen.getByLabelText("Show"), { target: { value } });
  };

  it("a reload keeps the search and the Show choice, and shows the Verified chip once", () => {
    state.users = directory();
    const first = render(<PeoplePage />);
    fireEvent.change(screen.getByRole("searchbox", { name: "Search people" }), {
      target: { value: "haddad" },
    });
    chooseShow("verified");
    expect(window.location.search).toBe("?q=haddad&show=verified");
    first.unmount();

    render(<PeoplePage />);
    expect(
      (
        screen.getByRole("searchbox", {
          name: "Search people",
        }) as HTMLInputElement
      ).value,
    ).toBe("haddad");
    expect(screen.getAllByRole("listitem")).toHaveLength(1);
    expect(screen.getByText("Cy Haddad")).toBeTruthy();
    expect(
      screen.getAllByRole("button", { name: "Clear Verified filter" }),
    ).toHaveLength(1);
  });

  it("Back undoes the last filter change", async () => {
    state.users = directory();
    render(<PeoplePage />);
    expect(screen.getAllByRole("listitem")).toHaveLength(3);
    chooseShow("verified");
    expect(screen.getAllByRole("listitem")).toHaveLength(2);

    window.history.back();
    await waitFor(() =>
      expect(screen.getAllByRole("listitem")).toHaveLength(3),
    );
    expect(window.location.search).toBe("");
  });
});

describe("PeoplePage states", () => {
  it("shows a skeleton labelled for people while they load", () => {
    state.users = idleQuery;
    render(<PeoplePage />);
    expect(screen.getByRole("status").textContent).toContain("Loading");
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
    fireEvent.click(screen.getByRole("button", { name: "Retry" }));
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
