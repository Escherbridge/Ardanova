// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { TRPCClientError } from "@trpc/client";
import { afterEach, describe, expect, it, vi } from "vitest";

import { requestCompose } from "./composer/compose-request";
import { FieldNoteComposer } from "./field-note-composer";
import { renderWithTrpcEdge, type EdgeHandler } from "./trpc-test-edge";

const author = { id: "user-ada", name: "Ada Lovelace", image: null };

const published = (overrides: Record<string, unknown> = {}) => ({
  cardId: "card-1",
  outcome: "Created",
  subjectKind: "NOTE",
  subjectId: null,
  audience: "PUBLIC",
  ...overrides,
});

/** A failure shaped like the tRPC error the router throws, so `error.data.code` is what the composer reads. */
const failure = (
  code: string,
  message: string,
  data: Record<string, unknown> = {},
) =>
  new TRPCClientError(message, {
    result: {
      error: { message, code: -32603, data: { code, ...data } },
    } as never,
  });

const barn = {
  id: "project-barn",
  title: "Barn raising",
  slug: "barn-raising",
  summary: null,
  status: "PUBLISHED",
  categories: [],
};

/** Every read the composer can make, answering a member with one project, one open task and one guild. */
function handlers(overrides: Record<string, EdgeHandler> = {}) {
  return {
    "project.getMyMemberships": () => [barn],
    "guild.getMyMemberships": () => [
      { id: "guild-framers", name: "Timber framers", slug: "framers" },
    ],
    "task.getMyTasks": () => ({
      items: [
        {
          id: "task-roof",
          projectId: "project-barn",
          title: "Frame the roof",
          status: "TODO",
        },
        {
          id: "task-done",
          projectId: "project-barn",
          title: "Pour the footing",
          status: "COMPLETED",
        },
      ],
    }),
    "opportunity.getMyOpportunities": () => [
      { id: "opp-carpenter", title: "Lead carpenter" },
    ],
    "event.getMyEvents": () => [],
    "governance.getMyProposals": () => [],
    "product.getByProjectId": () => [],
    "task.getAll": () => ({
      items: [{ id: "task-roof", title: "Frame the roof", status: "TODO" }],
    }),
    "feed.publish": () => published(),
    "feed.getPage": () => ({ items: [], nextCursor: null }),
    "feed.newSince": () => ({ count: 0, capped: false }),
    ...overrides,
  };
}

const publishCalls = (calls: { path: string; input: unknown }[]) =>
  calls.filter((call) => call.path === "feed.publish").map((c) => c.input);

async function openComposer() {
  fireEvent.click(
    await screen.findByRole("button", { name: "Post an update" }),
  );
  return screen.findByRole("radiogroup", { name: "What are you posting" });
}

const words = (name: string) => screen.getByRole("textbox", { name });

afterEach(() => {
  cleanup();
  window.history.replaceState(null, "", "/");
});

describe("FieldNoteComposer: one place to post", () => {
  it("opens in place from a collapsed launcher into a named radiogroup whose arrow keys rove", async () => {
    renderWithTrpcEdge(<FieldNoteComposer author={author} />, handlers());
    expect(screen.queryByRole("radiogroup")).toBeNull();

    const group = await openComposer();
    const radios = within(group).getAllByRole("radio");
    expect(radios.map((radio) => radio.textContent)).toEqual([
      "Update",
      "Ask for help",
      "Share something of mine",
    ]);
    // Opening hands the keyboard to the picker's one tab stop.
    expect(document.activeElement).toBe(radios[0]);
    expect(radios.map((radio) => radio.tabIndex)).toEqual([0, -1, -1]);

    fireEvent.keyDown(radios[0], { key: "ArrowRight" });
    expect(radios[1].getAttribute("aria-checked")).toBe("true");
    expect(document.activeElement).toBe(radios[1]);
    expect(radios.map((radio) => radio.tabIndex)).toEqual([-1, 0, -1]);

    fireEvent.keyDown(radios[1], { key: "ArrowLeft" });
    fireEvent.keyDown(radios[0], { key: "ArrowLeft" });
    expect(radios[2].getAttribute("aria-checked")).toBe("true");
  });

  it("posts an update as a NOTE, clears the draft and hands the server's answer to the page", async () => {
    const onPublishResult = vi.fn();
    const { calls } = renderWithTrpcEdge(
      <FieldNoteComposer author={author} onPublishResult={onPublishResult} />,
      handlers(),
    );
    await openComposer();

    fireEvent.change(words("Your update"), {
      target: { value: "  Roof trusses are up.  " },
    });
    fireEvent.click(screen.getByRole("button", { name: "Post update" }));

    await waitFor(() => expect(onPublishResult).toHaveBeenCalledOnce());
    expect(publishCalls(calls)).toEqual([
      {
        subjectKind: "NOTE",
        content: "Roof trusses are up.",
        visibility: "PUBLIC",
      },
    ]);
    expect(onPublishResult.mock.calls[0]?.[0]).toMatchObject({
      cardId: "card-1",
    });
    // Back to the launcher; the next open starts empty.
    fireEvent.click(screen.getByRole("button", { name: "Post an update" }));
    expect((words("Your update") as HTMLTextAreaElement).value).toBe("");
  });

  it("asks for help on one of my open tasks, and never offers a finished one", async () => {
    const { calls } = renderWithTrpcEdge(
      <FieldNoteComposer author={author} />,
      handlers(),
    );
    const group = await openComposer();
    fireEvent.click(within(group).getByRole("radio", { name: "Ask for help" }));

    const list = await screen.findByRole("listbox", {
      name: "Your open tasks",
    });
    const options = await within(list).findAllByRole("option");
    expect(options.map((option) => option.textContent)).toEqual([
      "TaskFrame the roof",
    ]);

    fireEvent.change(words("Your ask"), {
      target: { value: "Need two hands on Saturday" },
    });
    // Words alone are not enough: the task is the subject.
    expect(
      screen.getByRole<HTMLButtonElement>("button", {
        name: "Ask for help",
      }).disabled,
    ).toBe(true);
    fireEvent.click(options[0]);
    fireEvent.click(screen.getByRole("button", { name: "Ask for help" }));

    await waitFor(() => expect(publishCalls(calls)).toHaveLength(1));
    expect(publishCalls(calls)[0]).toEqual({
      subjectKind: "TASK",
      subjectId: "task-roof",
      ask: true,
      content: "Need two hands on Saturday",
    });
  });

  it("also lists open tasks nobody holds yet on projects I belong to, read per project and never a finished one", async () => {
    const { calls } = renderWithTrpcEdge(
      <FieldNoteComposer author={author} />,
      handlers({
        "task.getAll": () => ({
          items: [
            {
              id: "task-roof",
              projectId: "project-barn",
              title: "Frame the roof",
              status: "TODO",
            },
            {
              id: "task-gutters",
              projectId: "project-barn",
              title: "Hang the gutters",
              status: "TODO",
            },
            {
              id: "task-paint",
              projectId: "project-barn",
              title: "Paint the door",
              status: "COMPLETED",
            },
          ],
        }),
      }),
    );
    const group = await openComposer();
    fireEvent.click(within(group).getByRole("radio", { name: "Ask for help" }));

    const list = await screen.findByRole("listbox", {
      name: "Your open tasks",
    });
    await within(list).findByRole("option", { name: /Hang the gutters/ });
    // My assigned task arrives from both reads and shows once.
    expect(
      within(list)
        .getAllByRole("option")
        .map((option) => option.textContent),
    ).toEqual(["TaskFrame the roof", "TaskHang the gutters"]);
    expect(calls.find((call) => call.path === "task.getAll")?.input).toEqual({
      projectId: "project-barn",
      askable: true,
      limit: 100,
    });

    fireEvent.click(within(list).getByRole("option", { name: /gutters/ }));
    fireEvent.change(words("Your ask"), { target: { value: "Need a ladder" } });
    fireEvent.click(screen.getByRole("button", { name: "Ask for help" }));

    await waitFor(() => expect(publishCalls(calls)).toHaveLength(1));
    expect(publishCalls(calls)[0]).toEqual({
      subjectKind: "TASK",
      subjectId: "task-gutters",
      ask: true,
      content: "Need a ladder",
    });
  });

  it("shares a project of mine from a searchable list, with optional words, and states its audience read-only", async () => {
    const { calls } = renderWithTrpcEdge(
      <FieldNoteComposer author={author} />,
      handlers(),
    );
    const group = await openComposer();
    fireEvent.click(
      within(group).getByRole("radio", { name: "Share something of mine" }),
    );

    const list = await screen.findByRole("listbox", { name: "Your items" });
    await within(list).findByRole("option", { name: /Barn raising/ });
    // One list, every kind, each row showing its kind.
    expect(
      within(list)
        .getAllByRole("option")
        .map((option) => option.textContent),
    ).toEqual(
      expect.arrayContaining([
        "ProjectBarn raising",
        "TaskFrame the roof",
        "Job postLead carpenter",
        "GuildTimber framers",
      ]),
    );

    fireEvent.change(screen.getByRole("searchbox"), {
      target: { value: "barn" },
    });
    expect(within(list).getAllByRole("option")).toHaveLength(1);

    fireEvent.click(within(list).getByRole("option", { name: /Barn raising/ }));
    // An object's audience is the object's: stated, not chosen.
    expect(screen.queryByRole("button", { name: /Who can read/ })).toBeNull();
    screen.getByText(/Visible to:/);

    fireEvent.change(words("Your note"), { target: { value: "Come see it" } });
    fireEvent.click(screen.getByRole("button", { name: "Share project" }));

    await waitFor(() => expect(publishCalls(calls)).toHaveLength(1));
    expect(publishCalls(calls)[0]).toEqual({
      subjectKind: "PROJECT",
      subjectId: "project-barn",
      content: "Come see it",
    });
  });

  it("offers Create new… for each kind, returning to Home, and none for shop items", async () => {
    renderWithTrpcEdge(<FieldNoteComposer author={author} />, handlers());
    const group = await openComposer();
    fireEvent.click(
      within(group).getByRole("radio", { name: "Share something of mine" }),
    );

    const create = await screen.findByRole("navigation", {
      name: "Create new",
    });
    expect(
      within(create)
        .getAllByRole("link")
        .map((link) => [link.textContent, link.getAttribute("href")]),
    ).toEqual([
      ["Project", "/projects/create?returnTo=/dashboard"],
      ["Task", "/tasks/create?returnTo=/dashboard"],
      ["Job post", "/opportunities/create?returnTo=/dashboard"],
      ["Event", "/events/create?returnTo=/dashboard"],
      ["Guild", "/guilds/create?returnTo=/dashboard"],
      ["Proposal", "/governance/create?returnTo=/dashboard"],
    ]);
  });

  it.each([
    [
      "403",
      failure("FORBIDDEN", "Forbidden"),
      "You can share this once you are on its team.",
    ],
    [
      "404",
      failure("NOT_FOUND", "Not found"),
      "That item is no longer available.",
    ],
    [
      "422 with the server's sentence",
      failure("UNPROCESSABLE_CONTENT", "The project is still a draft."),
      "This can't be posted yet. The project is still a draft.",
    ],
    [
      "422 whose message is a code",
      failure("UNPROCESSABLE_CONTENT", "PROJECT_NOT_ELIGIBLE"),
      "This can't be posted yet.",
    ],
    [
      "429",
      failure("TOO_MANY_REQUESTS", "Too many", { retryAfterSeconds: 540 }),
      "You've posted a lot this hour. Try again in 9 minutes.",
    ],
  ])(
    "a %s refusal reads as a plain sentence and keeps the draft",
    async (_status, error, sentence) => {
      renderWithTrpcEdge(
        <FieldNoteComposer author={author} />,
        handlers({
          "feed.publish": () => {
            throw error;
          },
        }),
      );
      await openComposer();
      fireEvent.change(words("Your update"), {
        target: { value: "Keep these words" },
      });
      fireEvent.click(screen.getByRole("button", { name: "Post update" }));

      const alert = await screen.findByRole("alert");
      expect(alert.textContent).toBe(sentence);
      expect((words("Your update") as HTMLTextAreaElement).value).toBe(
        "Keep these words",
      );
      // Still open and still sendable: nothing was lost.
      expect(
        screen.getByRole<HTMLButtonElement>("button", {
          name: "Post update",
        }).disabled,
      ).toBe(false);
    },
  );

  it("explains a disabled submit through aria-describedby", async () => {
    renderWithTrpcEdge(<FieldNoteComposer author={author} />, handlers());
    const group = await openComposer();

    const submit = screen.getByRole("button", { name: "Post update" });
    expect((submit as HTMLButtonElement).disabled).toBe(true);
    const reason = () =>
      document.getElementById(submit.getAttribute("aria-describedby") ?? "")
        ?.textContent;
    expect(reason()).toBe("Write something first");

    fireEvent.click(
      within(group).getByRole("radio", { name: "Share something of mine" }),
    );
    expect(
      document.getElementById(
        screen
          .getByRole("button", { name: "Share" })
          .getAttribute("aria-describedby") ?? "",
      )?.textContent,
    ).toBe("Pick something to share first");
  });

  it("opens and focuses itself for a #compose link and for a request from elsewhere on the page", async () => {
    // A link followed on load: the hash is already there and no hashchange will ever fire for it.
    window.history.replaceState(null, "", "#compose");
    renderWithTrpcEdge(<FieldNoteComposer author={author} />, handlers());

    const group = await screen.findByRole("radiogroup", {
      name: "What are you posting",
    });
    await waitFor(() =>
      expect(document.activeElement).toBe(
        within(group).getByRole("radio", { name: "Update" }),
      ),
    );

    // Cancel closes it, and the #compose still in the URL does not reopen it.
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));
    expect(screen.queryByRole("radiogroup")).toBeNull();
    // Following a #compose link while on the page opens it again (a hashchange)...
    window.location.hash = "";
    window.location.hash = "#compose";
    await screen.findByRole("radiogroup", { name: "What are you posting" });
    // ...and so does a request from elsewhere on the page.
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));
    requestCompose();
    await screen.findByRole("radiogroup", { name: "What are you posting" });
  });

  it("opens on the member introduction when asked, and publishes it as a MEMBER card", async () => {
    const { calls } = renderWithTrpcEdge(
      <FieldNoteComposer author={author} />,
      handlers({
        "feed.publish": () => published({ subjectKind: "MEMBER" }),
      }),
    );
    await screen.findByRole("button", { name: "Post an update" });
    requestCompose({ introduction: true });

    const group = await screen.findByRole("radiogroup", {
      name: "What are you posting",
    });
    expect(
      within(group)
        .getByRole("radio", { name: "Introduction" })
        .getAttribute("aria-checked"),
    ).toBe("true");

    fireEvent.change(words("Your introduction"), {
      target: { value: "I frame timber." },
    });
    fireEvent.click(screen.getByRole("button", { name: "Post introduction" }));

    await waitFor(() => expect(publishCalls(calls)).toHaveLength(1));
    expect(publishCalls(calls)[0]).toEqual({
      subjectKind: "MEMBER",
      content: "I frame timber.",
    });
  });

  it("fixes the task for a work-item ask and sends it as a help request", async () => {
    const { calls } = renderWithTrpcEdge(
      <FieldNoteComposer
        author={author}
        projectId="project-barn"
        taskId="task-roof"
      />,
      handlers(),
    );
    // Opens expanded: no launcher, no picker, the task is named.
    await screen.findByText("Frame the roof");
    expect(screen.queryByRole("radiogroup")).toBeNull();

    fireEvent.change(words("Your ask"), { target: { value: "Who can help?" } });
    fireEvent.click(screen.getByRole("button", { name: "Ask for help" }));

    await waitFor(() => expect(publishCalls(calls)).toHaveLength(1));
    expect(publishCalls(calls)[0]).toEqual({
      subjectKind: "TASK",
      subjectId: "task-roof",
      ask: true,
      content: "Who can help?",
    });
  });
});
