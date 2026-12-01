// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

const projectsQuery = vi.hoisted(() => ({
  current: {} as Record<string, unknown>,
}));

vi.mock("next/navigation", () => ({ usePathname: () => "/projects" }));
vi.mock("~/hooks/use-enum", () => ({
  useEnumOptions: () => ({ options: [] }),
}));
vi.mock("~/trpc/react", () => ({
  api: { project: { getAll: { useQuery: () => projectsQuery.current } } },
}));

const { default: ProjectsBrowser } = await import("./projects-browser");

afterEach(cleanup);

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
