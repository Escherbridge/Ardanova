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
  pbis: [] as unknown[],
}));

vi.mock("next-auth/react", () => ({
  useSession: () => ({ status: "authenticated" }),
}));
vi.mock("next/navigation", () => ({
  usePathname: () => "/tasks",
  useRouter: () => ({ replace: vi.fn() }),
  useSearchParams: () => new URLSearchParams(),
}));
vi.mock("~/trpc/react", () => {
  const mutation = () => ({ mutate: vi.fn(), isPending: false });
  return {
    api: {
      task: {
        getMyTasks: { useQuery: () => tasksQuery.current },
        updateStatus: { useMutation: mutation },
      },
      backlog: { updatePbiStatus: { useMutation: mutation } },
      useUtils: () => ({
        task: { getMyTasks: { invalidate: vi.fn() } },
        backlog: {
          getPbisByProjectId: {
            fetch: () => Promise.resolve(tasksQuery.pbis),
          },
        },
      }),
    },
  };
});

const { default: TasksPage } = await import("./page");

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

describe("/tasks list states", () => {
  it("shows a labelled skeleton while tasks load", () => {
    setQuery({ isLoading: true });
    render(<TasksPage />);
    expect(screen.getByRole("status").textContent).toContain("Loading");
  });

  it("shows a failed load with Try again, which refetches, and no raw error text", () => {
    const refetch = vi.fn();
    setQuery({
      isError: true,
      error: { message: '[{"code":"invalid_type"}] raw zod dump' },
      refetch,
    });
    render(<TasksPage />);
    expect(screen.getByRole("alert").textContent).toContain(
      "Tasks didn't load",
    );
    expect(screen.queryByText(/raw zod dump/)).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Retry" }));
    expect(refetch).toHaveBeenCalledTimes(1);
  });

  it("shows the empty state with one New task action", () => {
    setQuery({ data: emptyTasks });
    render(<TasksPage />);
    expect(
      screen.getByRole("heading", { name: "No tasks yet" }).textContent,
    ).toBe("No tasks yet");
    expect(screen.getAllByRole("link", { name: "New task" })).toHaveLength(1);
  });

  it("names the filters when the search leaves nothing, and the one Clear all empties the search", () => {
    setQuery({ data: emptyTasks });
    render(<TasksPage />);
    const search = screen.getByRole("searchbox", { name: "Search tasks" });
    fireEvent.change(search, { target: { value: "barn" } });

    screen.getByRole("heading", { name: "Nothing matches these filters" });
    expect(screen.getAllByRole("button", { name: "Clear all" })).toHaveLength(
      1,
    );
    fireEvent.click(screen.getByRole("button", { name: "Clear all" }));
    expect((search as HTMLInputElement).value).toBe("");
    expect(window.location.search).toBe("");
  });

  it("keeps one h1 titled My tasks, with New Item in the page header", () => {
    setQuery({ data: emptyTasks });
    render(<TasksPage />);
    const headings = screen.getAllByRole("heading", { level: 1 });
    expect(headings).toHaveLength(1);
    expect(headings[0]?.textContent).toBe("My tasks");
    expect(
      within(screen.getByRole("banner")).getByRole("link", {
        name: "New Item",
      }).textContent,
    ).toContain("New Item");
  });

  it("with nothing yet, New Item goes straight to the create flow instead of opening a menu", () => {
    setQuery({ data: emptyTasks });
    render(<TasksPage />);
    expect(
      within(screen.getByRole("banner"))
        .getByRole("link", { name: "New Item" })
        .getAttribute("href"),
    ).toBe("/tasks/create?type=task");
  });

  it("with tasks present, New Item is a menu button offering task and backlog item", () => {
    setQuery({
      data: {
        items: [
          {
            id: "task-1",
            projectId: "project-1",
            title: "Frame the roof",
            description: "",
            status: "TODO",
            priority: "MEDIUM",
            taskType: "FEATURE",
            createdAt: "2026-11-01T00:00:00Z",
            updatedAt: "2026-11-02T00:00:00Z",
          },
        ],
        totalCount: 1,
      },
    });
    render(<TasksPage />);
    expect(
      within(screen.getByRole("banner"))
        .getByRole("button", {
          name: "New Item",
        })
        .getAttribute("aria-haspopup"),
    ).toBe("menu");
  });
});

const filledPrimaries = (root: HTMLElement) =>
  Array.from(
    root.querySelectorAll<HTMLElement>("a, button, [role=tab]"),
  ).filter((element) => /(^|\s)bg-primary(\s|$)/.test(element.className));

describe("/tasks: one primary, no invented sprint", () => {
  it("an empty page has New Item as its one filled primary and shows no sprint progress", () => {
    setQuery({ data: emptyTasks });
    const { container } = render(<TasksPage />);

    expect(
      filledPrimaries(container).map((element) => element.textContent),
    ).toEqual(["New Item"]);
    expect(screen.getByRole("link", { name: "New task" })).toBeTruthy();
    expect(screen.queryByText(/Sprint Progress/)).toBeNull();
    expect(screen.queryByRole("progressbar")).toBeNull();
    expect(container.textContent).not.toMatch(/\d+\/\d+ SP/);
  });

  it("shows sprint progress with the real denominator once backlog items carry story points", async () => {
    tasksQuery.pbis = [
      {
        id: "pbi-1",
        projectId: "project-1",
        title: "Roof frame",
        status: "DONE",
        priority: "MEDIUM",
        storyPoints: 3,
      },
      {
        id: "pbi-2",
        projectId: "project-1",
        title: "Gutters",
        status: "NEW",
        priority: "MEDIUM",
        storyPoints: 2,
      },
    ];
    setQuery({
      data: {
        items: [
          {
            id: "task-1",
            projectId: "project-1",
            title: "Frame the roof",
            description: "",
            status: "IN_PROGRESS",
            priority: "MEDIUM",
            taskType: "FEATURE",
            createdAt: "2026-11-01T00:00:00Z",
            updatedAt: "2026-11-02T00:00:00Z",
          },
        ],
        totalCount: 1,
      },
    });
    render(<TasksPage />);

    expect(await screen.findByText("3/5 SP")).toBeTruthy();
    tasksQuery.pbis = [];
  });
});

describe("/tasks: due dates are calendar dates", () => {
  const originalTimeZone = process.env.TZ;
  afterEach(() => {
    vi.useRealTimers();
    if (originalTimeZone === undefined) delete process.env.TZ;
    else process.env.TZ = originalTimeZone;
  });

  const dueTask = (dueDate: string) => ({
    items: [
      {
        id: "task-due",
        projectId: "project-1",
        title: "Pour the footing",
        description: "",
        status: "TODO",
        priority: "MEDIUM",
        taskType: "FEATURE",
        dueDate,
        createdAt: "2026-02-01T00:00:00Z",
        updatedAt: "2026-02-02T00:00:00Z",
      },
    ],
    totalCount: 1,
  });

  it("reads a far-off due date as its stored calendar day for a viewer west of UTC", async () => {
    process.env.TZ = "America/Denver";
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date("2026-03-01T18:00:00.000Z"));
    setQuery({ data: dueTask("2026-03-30T00:00:00.000Z") });
    render(<TasksPage />);

    expect((await screen.findAllByText("3/30/2026")).length).toBeGreaterThan(0);
    expect(screen.queryByText("3/29/2026")).toBeNull();
  });

  it("calls a task due today 'Due today' on its due evening, not overdue", async () => {
    process.env.TZ = "America/Denver";
    vi.useFakeTimers({ toFake: ["Date"] });
    // 10 Mar 20:00 in Denver is already 11 Mar 02:00 UTC.
    vi.setSystemTime(new Date("2026-03-11T02:00:00.000Z"));
    setQuery({ data: dueTask("2026-03-10T00:00:00.000Z") });
    render(<TasksPage />);

    expect((await screen.findAllByText("Due today")).length).toBeGreaterThan(0);
    expect(screen.queryByText(/overdue/)).toBeNull();
  });
});
