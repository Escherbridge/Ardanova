// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

const tasksQuery = vi.hoisted(() => ({
  current: {} as Record<string, unknown>,
}));

vi.mock("next-auth/react", () => ({
  useSession: () => ({ status: "authenticated" }),
}));
vi.mock("~/trpc/react", () => ({
  api: {
    task: {
      getMyTasks: { useQuery: () => tasksQuery.current },
      getAll: { useQuery: () => tasksQuery.current },
    },
  },
}));

const { default: DashboardTasksPage } = await import("./page");

afterEach(() => {
  cleanup();
  window.history.replaceState(null, "", "/");
});

function setQuery(overrides: Record<string, unknown>) {
  tasksQuery.current = {
    data: undefined,
    isLoading: false,
    isFetching: false,
    isError: false,
    error: null,
    refetch: vi.fn(),
    ...overrides,
  };
}

const emptyTasks = { items: [], totalCount: 0 };

describe("/dashboard/tasks list states", () => {
  it("shows a labelled skeleton while tasks load", () => {
    setQuery({ isLoading: true });
    render(<DashboardTasksPage />);
    expect(screen.getByRole("status").textContent).toContain("Loading");
  });

  it("shows a failed load with Try again, which refetches, and no raw error text", () => {
    const refetch = vi.fn();
    setQuery({
      isError: true,
      error: { message: "upstream stack trace detail" },
      refetch,
    });
    render(<DashboardTasksPage />);
    expect(screen.getByRole("alert").textContent).toContain(
      "Tasks didn't load",
    );
    expect(screen.queryByText(/stack trace/)).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Retry" }));
    expect(refetch).toHaveBeenCalledTimes(1);
  });

  it("shows the empty state with one New task action", () => {
    setQuery({ data: emptyTasks });
    render(<DashboardTasksPage />);
    const panel = screen.getByRole("tabpanel");
    expect(
      within(panel).getByRole("heading", { name: "No tasks yet" }).textContent,
    ).toBe("No tasks yet");
    expect(
      within(panel).getAllByRole("link", { name: "New task" }),
    ).toHaveLength(1);
  });

  it("names the filters when the search leaves nothing, and the one Clear all empties the search", () => {
    setQuery({ data: emptyTasks });
    render(<DashboardTasksPage />);
    const search = screen.getByRole("searchbox", { name: "Search tasks" });
    fireEvent.change(search, { target: { value: "barn" } });

    const panel = screen.getByRole("tabpanel");
    within(panel).getByRole("heading", {
      name: "Nothing matches these filters",
    });
    expect(screen.getAllByRole("button", { name: "Clear all" })).toHaveLength(
      1,
    );
    fireEvent.click(screen.getByRole("button", { name: "Clear all" }));
    expect((search as HTMLInputElement).value).toBe("");
    expect(window.location.search).toBe("");
  });

  it("keeps one h1 titled Tasks and a single New Task action in the header", () => {
    setQuery({ data: emptyTasks });
    render(<DashboardTasksPage />);
    const headings = screen.getAllByRole("heading", { level: 1 });
    expect(headings).toHaveLength(1);
    expect(headings[0]?.textContent).toBe("Tasks");
    expect(
      within(screen.getByRole("banner")).getByRole("link", {
        name: "New Task",
      }).textContent,
    ).toContain("New Task");
  });
});

describe("/dashboard/tasks: due dates are calendar dates", () => {
  const originalTimeZone = process.env.TZ;
  afterEach(() => {
    vi.useRealTimers();
    if (originalTimeZone === undefined) delete process.env.TZ;
    else process.env.TZ = originalTimeZone;
  });

  it("calls a task due today 'Due today' on its due evening west of UTC, not overdue", () => {
    process.env.TZ = "America/Denver";
    vi.useFakeTimers({ toFake: ["Date"] });
    // 10 Mar 20:00 in Denver is already 11 Mar 02:00 UTC.
    vi.setSystemTime(new Date("2026-03-11T02:00:00.000Z"));
    setQuery({
      data: {
        items: [
          {
            id: "task-due",
            projectId: "project-1",
            title: "Pour the footing",
            description: "",
            status: "TODO",
            priority: "MEDIUM",
            taskType: "FEATURE",
            dueDate: "2026-03-10T00:00:00.000Z",
            createdAt: "2026-02-01T00:00:00Z",
            updatedAt: "2026-02-02T00:00:00Z",
          },
        ],
        totalCount: 1,
      },
    });
    render(<DashboardTasksPage />);

    expect(screen.getAllByText("Due today").length).toBeGreaterThan(0);
    expect(screen.queryByText(/overdue/)).toBeNull();
  });
});
