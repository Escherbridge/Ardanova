// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { socialPostFor } from "~/lib/feed/list-social-test-support";

const social = vi.hoisted(() => ({
  items: [] as unknown[],
  failing: false,
}));
const listQuery = vi.hoisted(() => ({
  current: {} as Record<string, unknown>,
}));

// Edge: place search talks to tRPC; the list itself is what is under test.
vi.mock("~/components/geo/geo-filter-bar", () => ({
  GeoFilterBar: () => null,
}));
vi.mock("next-auth/react", () => ({
  useSession: () => ({
    data: { user: { id: "member-1" } },
    status: "authenticated",
  }),
}));
vi.mock("~/trpc/react", async () => ({
  api: (await import("~/lib/feed/list-social-test-support")).withListSocial(
    { opportunity: { getAll: { useQuery: () => listQuery.current } } },
    social,
  ),
}));

const { default: OpportunitiesPage } = await import("./page");

afterEach(() => {
  cleanup();
  social.items = [];
  social.failing = false;
});

function setQuery(overrides: Record<string, unknown>) {
  listQuery.current = {
    data: undefined,
    isLoading: false,
    isFetching: false,
    isError: false,
    error: null,
    refetch: vi.fn(),
    ...overrides,
  };
}

const emptyResult = { items: [], page: 1, totalCount: 0, totalPages: 0 };

describe("/opportunities list states", () => {
  it("announces a labelled skeleton while the list loads", () => {
    setQuery({ isLoading: true });
    render(<OpportunitiesPage />);
    expect(screen.getByRole("status").textContent).toContain(
      "Loading opportunities",
    );
  });

  it("shows a failed load with Try again, which refetches, and no raw error text", () => {
    const refetch = vi.fn();
    setQuery({
      isError: true,
      error: {
        message: "ExceptionHandlingMiddleware raw detail",
        data: { code: "INTERNAL_SERVER_ERROR" },
      },
      refetch,
    });
    render(<OpportunitiesPage />);
    expect(screen.getByRole("alert").textContent).toContain(
      "Opportunities didn't load",
    );
    expect(screen.queryByText(/raw detail/)).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    expect(refetch).toHaveBeenCalledTimes(1);
  });

  it("shows the empty state with one Post opportunity action", () => {
    setQuery({ data: emptyResult });
    render(<OpportunitiesPage />);
    const panel = screen.getByRole("tabpanel");
    expect(
      within(panel).getByRole("heading", { name: "No opportunities yet" })
        .textContent,
    ).toBe("No opportunities yet");
    expect(
      within(panel).getAllByRole("link", { name: "Post opportunity" }),
    ).toHaveLength(1);
  });

  it("offers Clear filters when the search leaves nothing, and clearing empties the search", () => {
    setQuery({ data: emptyResult });
    render(<OpportunitiesPage />);
    const search = screen.getByRole("textbox", {
      name: "Search opportunities",
    });
    fireEvent.change(search, { target: { value: "barn" } });

    const panel = screen.getByRole("tabpanel");
    expect(
      within(panel).getByRole("heading", { name: "No matches" }).textContent,
    ).toBe("No matches");
    fireEvent.click(
      within(panel).getByRole("button", { name: "Clear filters" }),
    );
    expect((search as HTMLInputElement).value).toBe("");
  });

  it("keeps one h1 titled Opportunities, with Post opportunity in the page header", () => {
    setQuery({ data: emptyResult });
    render(<OpportunitiesPage />);
    const headings = screen.getAllByRole("heading", { level: 1 });
    expect(headings).toHaveLength(1);
    expect(headings[0]?.textContent).toBe("Opportunities");
    const pageHeader = within(screen.getByRole("banner"));
    expect(
      pageHeader.getByRole("link", { name: "Post opportunity" }).textContent,
    ).toBe("Post opportunity");
  });
});

describe("/opportunities: deadlines are calendar dates", () => {
  const originalTimeZone = process.env.TZ;
  afterEach(() => {
    vi.useRealTimers();
    if (originalTimeZone === undefined) delete process.env.TZ;
    else process.env.TZ = originalTimeZone;
  });

  it("reads a deadline falling today as 'Today' on its evening west of UTC, not 'Expired'", () => {
    process.env.TZ = "America/Denver";
    vi.useFakeTimers({ toFake: ["Date"] });
    // 10 Mar 20:00 in Denver is already 11 Mar 02:00 UTC.
    vi.setSystemTime(new Date("2026-03-11T02:00:00.000Z"));
    setQuery({
      data: {
        items: [
          {
            id: "opp-1",
            title: "Frame the east wall",
            slug: "frame-the-east-wall",
            description: "Two hands for a Saturday build.",
            type: "TASK_BOUNTY",
            status: "OPEN",
            origin: "TASK_GENERATED",
            deadline: "2026-03-10T00:00:00.000Z",
            isRemote: true,
            applicationsCount: 0,
            poster: { id: "user-1", name: "Bea" },
            createdAt: "2026-03-01T12:00:00Z",
            updatedAt: "2026-03-01T12:00:00Z",
          },
        ],
        page: 1,
        totalCount: 1,
        totalPages: 1,
      },
    });
    render(<OpportunitiesPage />);

    expect(screen.getAllByText("Today").length).toBeGreaterThan(0);
    expect(screen.queryByText("Expired")).toBeNull();
  });
});

describe("OpportunitiesPage: a row's feed post", () => {
  it("shows the stream card's likes and replies for an object with a post, and none without", () => {
    setQuery({
      data: {
        items: [
          {
            id: "opp-1",
            title: "Frame the east wall",
            slug: "frame-the-east-wall",
            description: "Two hands for a Saturday build.",
            type: "TASK_BOUNTY",
            status: "OPEN",
            origin: "TASK_GENERATED",
            deadline: "2099-03-10T00:00:00.000Z",
            isRemote: true,
            applicationsCount: 0,
            posterId: "user-1",
            poster: { id: "user-1", name: "Bea" },
            createdAt: "2026-03-01T12:00:00Z",
            updatedAt: "2026-03-01T12:00:00Z",
          },
        ],
        page: 1,
        totalCount: 1,
        totalPages: 1,
      },
    });
    social.items = [socialPostFor("OPPORTUNITY", "opp-1")];
    render(<OpportunitiesPage />);
    const article = screen.getByRole("article");
    expect(article.textContent).toMatch(/3\s*likes/);
    expect(article.textContent).toMatch(/2\s*repl/);
    expect(within(article).getByRole("button", { name: /^Like/ })).toBeTruthy();
    cleanup();

    social.items = [];
    render(<OpportunitiesPage />);
    const bare = screen.getByRole("article");
    expect(bare.textContent).not.toMatch(/\d\s*likes/);
    expect(within(bare).queryByRole("button", { name: /^Like/ })).toBeNull();
  });
});
