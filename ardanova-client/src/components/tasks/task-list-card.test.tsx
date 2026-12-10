// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

import type { TaskRow } from "~/lib/feed/list-cards";

import { TaskListCard } from "./task-list-card";

vi.mock("~/trpc/react", () => ({ api: {} }));

afterEach(cleanup);

const row: TaskRow = {
  id: "task-1",
  title: "Frame the roof",
  description: "East side first",
  status: "REVIEW",
  priority: "HIGH",
  taskType: "FEATURE",
  assignee: { id: "user-a", name: "Ada Builder" },
  project: { id: "project-1", name: "Barn raising", slug: "barn-raising" },
  createdAt: "2026-11-01T00:00:00Z",
};

/** What a reader sees of one task card: the same on a page, a board column, a rail or the project tab. */
function seen() {
  const article = screen.getByRole("article");
  const action = article.querySelector<HTMLElement>("[data-primary-action]");
  return {
    kind: article.querySelector('[data-meta="kind"]')?.textContent?.trim(),
    state: article.querySelector("[data-feed-state]")?.textContent?.trim(),
    heading: within(article).getByRole("heading").textContent,
    action: action?.textContent,
    href: action?.getAttribute("href"),
    tags: within(article)
      .getAllByRole("link")
      .map((link) => link.getAttribute("href"))
      .filter((href) => href?.startsWith("/tag/")),
  };
}

describe("a task is one card wherever it is listed", () => {
  it("reads the same in a list and in a compact board column, with state, tag chips and one Open task action", () => {
    render(<TaskListCard row={row} density="comfortable" />);
    const inList = seen();
    expect(screen.getByRole("article").getAttribute("data-density")).toBe(
      "comfortable",
    );
    cleanup();

    render(<TaskListCard row={row} density="compact" />);
    expect(screen.getByRole("article").getAttribute("data-density")).toBe(
      "compact",
    );
    expect(seen()).toEqual(inList);

    expect(inList).toMatchObject({
      kind: "Task",
      state: "In review",
      heading: "Frame the roof",
      action: "Open task",
      href: "/tasks/task-1",
    });
    // Priority and type are the stream's hashtag chips.
    expect(inList.tags).toEqual(["/tag/high", "/tag/feature"]);
  });

  it("moves a task from the quiet status select without adding a second primary action", () => {
    const onMove = vi.fn();
    render(
      <TaskListCard
        row={row}
        move={{
          value: "REVIEW",
          options: [
            { id: "TODO", label: "To do" },
            { id: "REVIEW", label: "In review" },
            { id: "COMPLETED", label: "Completed" },
          ],
          onMove,
        }}
      />,
    );
    fireEvent.change(screen.getByLabelText("Move Frame the roof"), {
      target: { value: "COMPLETED" },
    });
    expect(onMove).toHaveBeenCalledWith("COMPLETED");
    expect(
      screen.getByRole("article").querySelectorAll("[data-primary-action]"),
    ).toHaveLength(1);
  });

  it("an unassigned task is owned by its project: the byline links there, not to a person", () => {
    render(<TaskListCard row={{ ...row, assignee: null }} />);
    const author = screen
      .getByRole("article")
      .querySelector('[data-meta="author"]');
    expect(author?.textContent).toBe("Barn raising");
    expect(author?.getAttribute("href")).toBe("/projects/barn-raising");
  });

  it("calls a past due date overdue until the task is completed", () => {
    const due = "2020-01-01T00:00:00Z";
    render(<TaskListCard row={{ ...row, dueDate: due }} />);
    expect(screen.getByText(/overdue/)).toBeTruthy();
    cleanup();
    render(
      <TaskListCard row={{ ...row, status: "COMPLETED", dueDate: due }} />,
    );
    const text = screen.getByRole("article").textContent;
    expect(text).not.toContain("overdue");
  });
});
