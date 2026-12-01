// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

const listQuery = vi.hoisted(() => ({
  current: {} as Record<string, unknown>,
}));

vi.mock("~/trpc/react", () => ({
  api: { opportunity: { getAll: { useQuery: () => listQuery.current } } },
}));

const { default: OpportunitiesPage } = await import("./page");

afterEach(cleanup);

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
