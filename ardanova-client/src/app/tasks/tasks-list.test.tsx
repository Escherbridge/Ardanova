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
        backlog: { getPbisByProjectId: { fetch: vi.fn() } },
      }),
    },
  };
});

const { default: TasksPage } = await import("./page");

afterEach(cleanup);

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
    expect(screen.getByRole("status").textContent).toContain("Loading tasks");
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
    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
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

  it("offers Clear filters when the search leaves nothing, and clearing empties the search", () => {
    setQuery({ data: emptyTasks });
    render(<TasksPage />);
    const search = screen.getByRole("textbox", { name: "Search tasks" });
    fireEvent.change(search, { target: { value: "barn" } });

    expect(
      screen.getByRole("heading", { name: "No matches" }).textContent,
    ).toBe("No matches");
    fireEvent.click(screen.getByRole("button", { name: "Clear filters" }));
    expect((search as HTMLInputElement).value).toBe("");
  });

  it("keeps one h1 titled My tasks, with the New Item menu in the page header", () => {
    setQuery({ data: emptyTasks });
    render(<TasksPage />);
    const headings = screen.getAllByRole("heading", { level: 1 });
    expect(headings).toHaveLength(1);
    expect(headings[0]?.textContent).toBe("My tasks");
    expect(
      within(screen.getByRole("banner")).getByRole("button", {
        name: "New Item",
      }).textContent,
    ).toContain("New Item");
  });
});
