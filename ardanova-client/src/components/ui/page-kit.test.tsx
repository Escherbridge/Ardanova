// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

import { Button } from "./button";
import { EmptyState } from "./empty-state";
import { FilterBar, FilterChip } from "./filter-bar";
import { PageHeader } from "./page-header";
import { QueryRegion, type QueryRegionQuery } from "./query-region";
import { StateBadge } from "./state-badge";

vi.mock("next/navigation", () => ({ usePathname: () => "/projects" }));

afterEach(cleanup);

function queryOf(
  overrides: Partial<QueryRegionQuery<string[]>>,
): QueryRegionQuery<string[]> {
  return {
    data: undefined,
    isLoading: false,
    isFetching: false,
    isError: false,
    error: null,
    refetch: vi.fn(),
    ...overrides,
  };
}

const emptyCopy = {
  title: "No projects yet",
  action: <Button>Define a project</Button>,
};

function region(query: QueryRegionQuery<string[]>) {
  return render(
    <QueryRegion query={query} label="projects" empty={emptyCopy}>
      {(rows) => (
        <ul>
          {rows.map((row) => (
            <li key={row}>{row}</li>
          ))}
        </ul>
      )}
    </QueryRegion>,
  );
}

describe("QueryRegion", () => {
  it("announces loading with a status region while the query has no data", () => {
    region(queryOf({ isLoading: true }));
    expect(screen.getByRole("status")).toHaveProperty(
      "textContent",
      "Loading projects",
    );
  });

  it("shows a failed query with a Retry that refetches", () => {
    const refetch = vi.fn();
    region(
      queryOf({
        isError: true,
        error: { data: { code: "INTERNAL_SERVER_ERROR" } },
        refetch,
      }),
    );
    expect(screen.getByRole("alert").textContent).toContain(
      "Projects didn't load",
    );
    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    expect(refetch).toHaveBeenCalledTimes(1);
  });

  it("shows the empty state with exactly one action", () => {
    region(queryOf({ data: [] }));
    expect(
      screen.getByRole("heading", { name: "No projects yet" }),
    ).toBeTruthy();
    expect(screen.getAllByRole("button")).toHaveLength(1);
  });

  it("renders content and says Updating while refetching", () => {
    const { rerender } = region(queryOf({ data: ["Barn raising"] }));
    expect(screen.getByText("Barn raising")).toBeTruthy();
    expect(screen.queryByText("Updating")).toBeNull();
    rerender(
      <QueryRegion
        query={queryOf({ data: ["Barn raising"], isFetching: true })}
        label="projects"
        empty={emptyCopy}
      >
        {(rows) => <p>{rows.join()}</p>}
      </QueryRegion>,
    );
    expect(screen.getByText("Updating")).toBeTruthy();
  });
});

describe("PageHeader", () => {
  it("renders one h1, its actions, and one closing rule", () => {
    render(
      <PageHeader
        title="Projects"
        kicker="Browse"
        actions={<Button>Define a project</Button>}
      />,
    );
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
    expect(screen.getByRole("heading", { level: 1 }).textContent).toBe(
      "Projects",
    );
    expect(screen.getAllByRole("separator")).toHaveLength(1);
    expect(
      screen.getByRole("button", { name: "Define a project" }),
    ).toBeTruthy();
  });
});

describe("EmptyState", () => {
  it("renders the single action it is given and none when omitted", () => {
    const { rerender } = render(
      <EmptyState title="No tasks yet" action={<Button>New task</Button>} />,
    );
    expect(screen.getAllByRole("button")).toHaveLength(1);
    rerender(<EmptyState title="No tasks yet" />);
    expect(screen.queryAllByRole("button")).toHaveLength(0);
  });
});

describe("FilterChip", () => {
  it("names its clear button and calls onClear", () => {
    const onClear = vi.fn();
    render(
      <FilterBar>
        <FilterChip label="Funding" onClear={onClear} />
      </FilterBar>,
    );
    fireEvent.click(
      screen.getByRole("button", { name: "Clear Funding filter" }),
    );
    expect(onClear).toHaveBeenCalledTimes(1);
  });
});

describe("StateBadge", () => {
  it("shows its text label with the tone it was given", () => {
    render(
      <StateBadge tone="signal" dot>
        Needs you
      </StateBadge>,
    );
    expect(screen.getByText("Needs you").getAttribute("data-tone")).toBe(
      "signal",
    );
  });
});
