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
const projectsQuery = vi.hoisted(() => ({
  current: {} as Record<string, unknown>,
}));

// Edge: place search talks to tRPC; the list itself is what is under test.
vi.mock("~/components/geo/geo-filter-bar", () => ({
  GeoFilterBar: () => null,
}));
vi.mock("next/navigation", () => ({ usePathname: () => "/projects" }));
vi.mock("~/hooks/use-enum", () => ({
  useEnumOptions: () => ({ options: [] }),
}));
vi.mock("next-auth/react", () => ({
  useSession: () => ({
    data: { user: { id: "member-1" } },
    status: "authenticated",
  }),
}));
vi.mock("~/trpc/react", async () => ({
  api: (await import("~/lib/feed/list-social-test-support")).withListSocial(
    { project: { getAll: { useQuery: () => projectsQuery.current } } },
    social,
  ),
}));

const { default: ProjectsBrowser } = await import("./projects-browser");

afterEach(() => {
  cleanup();
  social.items = [];
  social.failing = false;
});

function setQuery(overrides: Record<string, unknown>) {
  projectsQuery.current = {
    data: undefined,
    isLoading: false,
    isFetching: false,
    isError: false,
    error: null,
    refetch: vi.fn(),
    ...overrides,
  };
}

const emptyPage = { items: [], totalCount: 0, totalPages: 0 };

function projectFixture() {
  return {
    id: "project-1",
    slug: "barn-raising",
    title: "Barn raising",
    status: "OPEN",
    projectType: "COMMUNITY",
    categories: [],
    tags: null,
    createdAt: "2026-11-01T00:00:00Z",
    updatedAt: "2026-11-02T00:00:00Z",
    createdById: "user-1",
    createdBy: { name: "Bea", image: null },
    problemStatement: "The barn fell down.",
    solution: "Raise it together.",
    supportersCount: 0,
    votesCount: 0,
    currentFunding: 0,
    fundingGoal: null,
    featured: false,
  };
}

describe("/projects list states", () => {
  it("announces a labelled skeleton while the list loads", () => {
    setQuery({ isLoading: true });
    render(<ProjectsBrowser />);
    expect(screen.getByRole("status").textContent).toContain(
      "Loading projects",
    );
  });

  it("shows a failed load with Try again, which refetches, and no raw error text", () => {
    const refetch = vi.fn();
    setQuery({
      isError: true,
      error: {
        message: "PrismaClientKnownRequestError: raw database detail",
        data: { code: "INTERNAL_SERVER_ERROR" },
      },
      refetch,
    });
    render(<ProjectsBrowser />);
    expect(screen.getByRole("alert").textContent).toContain(
      "Projects didn't load",
    );
    expect(screen.queryByText(/raw database detail/)).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    expect(refetch).toHaveBeenCalledTimes(1);
  });

  it("shows the empty state with one action to define a project", () => {
    setQuery({ data: emptyPage });
    render(<ProjectsBrowser />);
    const panel = screen.getByRole("tabpanel");
    expect(
      within(panel).getByRole("heading", { name: "No projects yet" })
        .textContent,
    ).toBe("No projects yet");
    expect(
      within(panel).getAllByRole("link", { name: "Define a project" }),
    ).toHaveLength(1);
  });

  it("offers Clear filters, not a create action, when a filter leaves nothing", () => {
    setQuery({ data: emptyPage });
    render(<ProjectsBrowser />);
    const search = screen.getByRole("searchbox", {
      name: "Search all projects",
    });
    fireEvent.change(search, { target: { value: "barn" } });

    const panel = screen.getByRole("tabpanel");
    expect(
      within(panel).getByRole("heading", { name: "No matches" }).textContent,
    ).toBe("No matches");
    expect(
      within(panel).queryByRole("link", { name: "Define a project" }),
    ).toBeNull();
    fireEvent.click(
      within(panel).getByRole("button", { name: "Clear filters" }),
    );
    expect((search as HTMLInputElement).value).toBe("");
  });

  it("keeps one h1 and one Define a project primary action beside the list", () => {
    setQuery({
      data: { items: [projectFixture()], totalCount: 1, totalPages: 1 },
    });
    render(<ProjectsBrowser />);
    const headings = screen.getAllByRole("heading", { level: 1 });
    expect(headings).toHaveLength(1);
    expect(headings[0]?.textContent).toBe("Projects");
    expect(
      screen.getByRole("heading", { name: "Barn raising" }).textContent,
    ).toBe("Barn raising");
    expect(
      screen.getAllByRole("link", { name: "Define a project" }),
    ).toHaveLength(1);
  });
});

/** Every control drawn with the primary fill, however it is built (button, link or tab). */
const filledPrimaries = (root: HTMLElement) =>
  Array.from(
    root.querySelectorAll<HTMLElement>("a, button, [role=tab]"),
  ).filter((element) => /(^|\s)bg-primary(\s|$)/.test(element.className));

describe("/projects: one filled primary", () => {
  it("draws only Define a project in the primary fill; the selected ordering tab is ink", () => {
    setQuery({
      data: { items: [projectFixture()], totalCount: 1, totalPages: 1 },
    });
    const { container } = render(<ProjectsBrowser />);

    expect(
      filledPrimaries(container).map((element) => element.textContent),
    ).toEqual(["Define a project"]);
    const selected = screen
      .getAllByRole("tab")
      .find((tab) => tab.getAttribute("aria-selected") === "true");
    expect(selected?.className).toContain("bg-foreground");
  });

  it("with no projects, the empty state's Define a project is secondary to the header's", () => {
    setQuery({ data: emptyPage });
    const { container } = render(<ProjectsBrowser />);

    expect(filledPrimaries(container)).toHaveLength(1);
    expect(
      screen.getAllByRole("link", { name: "Define a project" }),
    ).toHaveLength(2);
  });

  it("renders each project through the shared feed card with Open project reachable", () => {
    setQuery({
      data: { items: [projectFixture()], totalCount: 1, totalPages: 1 },
    });
    render(<ProjectsBrowser />);
    const card = screen.getByRole("article");
    expect(card.hasAttribute("data-feed-item-card")).toBe(true);
    expect(
      within(card).getByRole("link", { name: "Open project" }),
    ).toBeTruthy();
  });
});

describe("ProjectsBrowser: a row's feed post", () => {
  it("shows the stream card's likes and replies for an object with a post, and none without", () => {
    setQuery({
      data: { items: [projectFixture()], totalCount: 1, totalPages: 1 },
    });
    social.items = [socialPostFor("PROJECT", "project-1")];
    render(<ProjectsBrowser />);
    const article = screen.getByRole("article");
    expect(article.textContent).toMatch(/3\s*likes/);
    expect(article.textContent).toMatch(/2\s*repl/);
    expect(within(article).getByRole("button", { name: /^Like/ })).toBeTruthy();
    cleanup();

    social.items = [];
    render(<ProjectsBrowser />);
    const bare = screen.getByRole("article");
    expect(bare.textContent).not.toMatch(/\d\s*likes/);
    expect(within(bare).queryByRole("button", { name: /^Like/ })).toBeNull();
  });
});
