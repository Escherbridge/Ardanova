// @vitest-environment jsdom
import { useRef } from "react";
import {
  cleanup,
  fireEvent,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { feedCardFixture } from "~/lib/feed/card-fixture";

import { FeedStream, type FeedStreamHandle } from "./feed-stream";
import { FieldNoteComposer } from "./field-note-composer";
import { renderWithTrpcEdge } from "./trpc-test-edge";

class QuietIntersectionObserver {
  observe = vi.fn();
  unobserve = vi.fn();
  disconnect = vi.fn();
  takeRecords = () => [];
}

beforeEach(() =>
  vi.stubGlobal("IntersectionObserver", QuietIntersectionObserver),
);
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

const author = { id: "user-ada", name: "Ada Lovelace", image: null };
const barn = {
  id: "project-barn",
  title: "Barn raising",
  slug: "barn-raising",
  summary: null,
  status: "PUBLISHED",
  categories: [],
};

/** Home in miniature: the composer above the stream, a publish refreshing the stream as the page does. */
function Home() {
  const stream = useRef<FeedStreamHandle>(null);
  return (
    <>
      <FieldNoteComposer
        author={author}
        onPublishResult={(result) =>
          void stream.current?.restartAndReveal(result.cardId)
        }
      />
      <FeedStream ref={stream} scope="home" viewerId={author.id} />
    </>
  );
}

/** The API's side of two tasks on one project: Ada holds "Frame the roof"; "Hang the gutters" is unassigned. */
function apiWithTwoOpenTasks() {
  const asked = new Set<string>();
  const publishes: unknown[] = [];
  const taskCard = (taskId: string, title: string) =>
    feedCardFixture({
      id: `card-${taskId}`,
      postType: "TASK_COMPLETED",
      title,
      body: title,
      bodyIsUserWritten: false,
      subject: { kind: "TASK", id: taskId },
      state: {
        code: "OPEN",
        label: "Open",
        changedAt: "2026-11-30T10:00:00Z",
        actorName: null,
      },
      activity: { count: 0, latest: [] },
      ...(asked.has(taskId)
        ? {
            task: {
              id: taskId,
              state: "OPEN" as const,
              assigneeName: null,
              paid: false,
            },
          }
        : {}),
    });
  const handlers = {
    "project.getMyMemberships": () => [barn],
    "guild.getMyMemberships": () => [],
    "task.getMyTasks": () => ({
      items: [
        {
          id: "task-roof",
          projectId: barn.id,
          title: "Frame the roof",
          status: "IN_PROGRESS",
          assignedToId: author.id,
        },
      ],
    }),
    // The API filters `askable` to tasks nobody holds, so only the gutters come back.
    "task.getAll": () => ({
      items: [
        {
          id: "task-gutters",
          projectId: barn.id,
          title: "Hang the gutters",
          status: "TODO",
          assignedToId: null,
        },
      ],
    }),
    "feed.getPage": () => ({
      items: [
        taskCard("task-roof", "Frame the roof"),
        taskCard("task-gutters", "Hang the gutters"),
      ],
      nextCursor: null,
    }),
    "feed.newSince": () => ({ count: 0, capped: false }),
    "feed.publish": (input: unknown) => {
      publishes.push(input);
      const { subjectId } = input as { subjectId: string };
      const outcome = asked.has(subjectId) ? "Updated" : "Created";
      asked.add(subjectId);
      return {
        cardId: `card-${subjectId}`,
        outcome,
        subjectKind: "TASK",
        subjectId,
        audience: "PUBLIC",
      };
    },
  };
  return { handlers, publishes };
}

const cards = () => screen.getAllByRole("article");
const cardFor = (title: string) =>
  cards().find((card) => within(card).queryByRole("heading", { name: title }))!;

async function askAbout(task: RegExp, words: string) {
  fireEvent.click(
    await screen.findByRole("button", { name: "Post an update" }),
  );
  fireEvent.click(await screen.findByRole("radio", { name: "Ask for help" }));
  const list = await screen.findByRole("listbox", { name: "Your open tasks" });
  fireEvent.click(await within(list).findByRole("option", { name: task }));
  fireEvent.change(screen.getByRole("textbox", { name: "Your ask" }), {
    target: { value: words },
  });
  fireEvent.click(screen.getByRole("button", { name: "Ask for help" }));
}

describe("Ask for help, from the composer to the feed", () => {
  it("lists the task I hold and the one nobody holds, and an ask marks that task's card instead of adding one", async () => {
    const { handlers, publishes } = apiWithTwoOpenTasks();
    renderWithTrpcEdge(<Home />, handlers);
    await screen.findByRole("heading", { name: "Hang the gutters" });
    expect(cards()).toHaveLength(2);
    expect(
      within(cardFor("Hang the gutters")).queryByText("Help requested"),
    ).toBeNull();

    fireEvent.click(
      await screen.findByRole("button", { name: "Post an update" }),
    );
    fireEvent.click(await screen.findByRole("radio", { name: "Ask for help" }));
    const list = await screen.findByRole("listbox", {
      name: "Your open tasks",
    });
    await within(list).findByRole("option", { name: /Hang the gutters/ });
    expect(
      within(list)
        .getAllByRole("option")
        .map((option) => option.textContent),
    ).toEqual(["TaskFrame the roof", "TaskHang the gutters"]);
    fireEvent.click(
      within(list).getByRole("option", { name: /Frame the roof/ }),
    );
    fireEvent.change(screen.getByRole("textbox", { name: "Your ask" }), {
      target: { value: "Need a second pair of hands" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Ask for help" }));

    await waitFor(() =>
      expect(
        within(cardFor("Frame the roof")).getByText("Help requested"),
      ).toBeTruthy(),
    );
    expect(publishes).toEqual([
      {
        subjectKind: "TASK",
        subjectId: "task-roof",
        ask: true,
        content: "Need a second pair of hands",
      },
    ]);
    // Still one card per task, and the other task is untouched.
    expect(cards()).toHaveLength(2);
    expect(
      within(cardFor("Hang the gutters")).queryByText("Help requested"),
    ).toBeNull();
  });

  it("asking again about the same unassigned task updates it in place and says so, with no second card", async () => {
    const { handlers, publishes } = apiWithTwoOpenTasks();
    renderWithTrpcEdge(<Home />, handlers);
    await screen.findByRole("heading", { name: "Hang the gutters" });

    await askAbout(/Hang the gutters/, "Need a ladder");
    await waitFor(() =>
      expect(
        within(cardFor("Hang the gutters")).getByText("Help requested"),
      ).toBeTruthy(),
    );

    await askAbout(/Hang the gutters/, "Saturday works best");
    await screen.findByText(/^Already in the feed/);

    expect(publishes).toHaveLength(2);
    expect(cards()).toHaveLength(2);
    expect(screen.getAllByText("Help requested")).toHaveLength(1);
  });
});
