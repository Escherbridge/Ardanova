// @vitest-environment jsdom
import { cleanup, fireEvent, screen, waitFor } from "@testing-library/react";
import { TRPCClientError } from "@trpc/client";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { GuildForm } from "~/components/guild-form";

import { ShareToFeedButton } from "./post-to-feed";
import { renderWithTrpcEdge, type EdgeHandler } from "./trpc-test-edge";

const push = vi.fn();
vi.mock("next/navigation", () => ({
  useRouter: () => ({ push, replace: push, prefetch: () => undefined }),
}));
vi.mock("next-auth/react", () => ({
  useSession: () => ({
    status: "authenticated",
    data: { expires: "2099-01-01T00:00:00Z", user: { id: "user-ada" } },
  }),
}));

const published = (overrides: Record<string, unknown> = {}) => ({
  cardId: "card-1",
  outcome: "Created",
  subjectKind: "GUILD",
  subjectId: "guild-framers",
  audience: "PUBLIC",
  ...overrides,
});

const failure = (code: string, message: string) =>
  new TRPCClientError(message, {
    result: {
      error: { message, code: -32603, data: { code } },
    } as never,
  });

const publishCalls = (calls: { path: string; input: unknown }[]) =>
  calls.filter((call) => call.path === "feed.publish").map((c) => c.input);

// Radix measures the checkbox with a ResizeObserver, which jsdom lacks.
beforeEach(() => {
  vi.stubGlobal(
    "ResizeObserver",
    class {
      observe = vi.fn();
      unobserve = vi.fn();
      disconnect = vi.fn();
    },
  );
});
afterEach(() => {
  cleanup();
  push.mockReset();
  vi.unstubAllGlobals();
});

/** Fills the guild form's required fields and presses Create guild. */
function createGuild() {
  fireEvent.change(screen.getByLabelText(/Guild Name/), {
    target: { value: "Timber framers" },
  });
  fireEvent.change(screen.getByLabelText(/Description/), {
    target: { value: "We frame barns together." },
  });
  fireEvent.change(screen.getByLabelText(/Contact Email/), {
    target: { value: "hello@framers.example" },
  });
  fireEvent.click(screen.getByRole("button", { name: "Create guild" }));
}

const guildCreated = () => ({ id: "guild-framers", slug: "timber-framers" });

describe("Post to the feed on a create form", () => {
  it("is ticked by default, states who will see it, publishes the new guild and then leaves", async () => {
    const { calls } = renderWithTrpcEdge(<GuildForm mode="create" />, {
      "guild.create": guildCreated,
      "feed.publish": () => published(),
    });
    const box = screen.getByRole("checkbox", { name: "Post to the feed" });
    expect(box.getAttribute("aria-checked")).toBe("true");
    screen.getByText("Visible to whoever can see the guild.");

    createGuild();

    await waitFor(() =>
      expect(push).toHaveBeenCalledWith("/guilds/timber-framers"),
    );
    expect(publishCalls(calls)).toEqual([
      { subjectKind: "GUILD", subjectId: "guild-framers" },
    ]);
  });

  it("unticked, creates and leaves without touching the feed", async () => {
    const { calls } = renderWithTrpcEdge(<GuildForm mode="create" />, {
      "guild.create": guildCreated,
    });
    fireEvent.click(screen.getByRole("checkbox", { name: "Post to the feed" }));
    createGuild();

    await waitFor(() =>
      expect(push).toHaveBeenCalledWith("/guilds/timber-framers"),
    );
    expect(publishCalls(calls)).toEqual([]);
  });

  it("a failed publish never undoes the create: it says so, stays put, and Try again repeats only the publish", async () => {
    let publishAttempts = 0;
    const { calls } = renderWithTrpcEdge(<GuildForm mode="create" />, {
      "guild.create": guildCreated,
      "feed.publish": () => {
        publishAttempts += 1;
        if (publishAttempts === 1)
          throw failure("INTERNAL_SERVER_ERROR", "down");
        return published();
      },
    });
    createGuild();

    const notice = await screen.findByRole("alert");
    expect(notice.textContent).toContain(
      "Created. It could not be posted to the feed.",
    );
    expect(push).not.toHaveBeenCalled();
    // The create is done: the form cannot create it twice.
    expect(
      screen.getByRole<HTMLButtonElement>("button", {
        name: "Create guild",
      }).disabled,
    ).toBe(true);

    fireEvent.click(screen.getByRole("button", { name: "Try again" }));

    await waitFor(() =>
      expect(push).toHaveBeenCalledWith("/guilds/timber-framers"),
    );
    expect(calls.filter((call) => call.path === "guild.create")).toHaveLength(
      1,
    );
    expect(publishCalls(calls)).toHaveLength(2);
  });

  it("Continue leaves for the new guild without a feed post", async () => {
    renderWithTrpcEdge(<GuildForm mode="create" />, {
      "guild.create": guildCreated,
      "feed.publish": () => {
        throw failure("FORBIDDEN", "Forbidden");
      },
    });
    createGuild();
    await screen.findByRole("alert");

    fireEvent.click(screen.getByRole("button", { name: "Continue" }));
    expect(push).toHaveBeenCalledWith("/guilds/timber-framers");
  });

  it("follows the returnTo the composer's Create new link carries, and ignores one that leaves the site", async () => {
    window.history.replaceState(null, "", "/guilds/create?returnTo=/dashboard");
    renderWithTrpcEdge(<GuildForm mode="create" />, {
      "guild.create": guildCreated,
      "feed.publish": () => published(),
    });
    createGuild();
    await waitFor(() => expect(push).toHaveBeenCalledWith("/dashboard"));

    cleanup();
    push.mockReset();
    window.history.replaceState(
      null,
      "",
      "/guilds/create?returnTo=https://evil.example/",
    );
    renderWithTrpcEdge(<GuildForm mode="create" />, {
      "guild.create": guildCreated,
      "feed.publish": () => published(),
    });
    createGuild();
    await waitFor(() =>
      expect(push).toHaveBeenCalledWith("/guilds/timber-framers"),
    );
    window.history.replaceState(null, "", "/");
  });
});

describe("Share to feed on an object's page", () => {
  const handlers = (answer: EdgeHandler): Record<string, EdgeHandler> => ({
    "feed.publish": answer,
  });

  it("opens a field for optional words and publishes the object with them", async () => {
    const { calls } = renderWithTrpcEdge(
      <ShareToFeedButton subjectKind="PROJECT" subjectId="project-barn" />,
      handlers(() => published({ subjectKind: "PROJECT" })),
    );
    fireEvent.click(screen.getByRole("button", { name: "Share to feed" }));
    fireEvent.change(screen.getByLabelText("Add a note (optional)"), {
      target: { value: "  Come and see  " },
    });
    fireEvent.click(screen.getByRole("button", { name: "Share" }));

    await screen.findByText(/Posted\./);
    expect(publishCalls(calls)).toEqual([
      {
        subjectKind: "PROJECT",
        subjectId: "project-barn",
        content: "Come and see",
      },
    ]);
  });

  it.each(["Updated", "Unchanged"])(
    "a %s answer says the object was already there and the note was added",
    async (outcome) => {
      renderWithTrpcEdge(
        <ShareToFeedButton subjectKind="TASK" subjectId="task-roof" />,
        handlers(() => published({ outcome, subjectKind: "TASK" })),
      );
      fireEvent.click(screen.getByRole("button", { name: "Share to feed" }));
      fireEvent.click(screen.getByRole("button", { name: "Share" }));

      await screen.findByText(/Already in the feed — your note was added\./);
    },
  );

  it("shows the server's refusal as a sentence and keeps the field open", async () => {
    renderWithTrpcEdge(
      <ShareToFeedButton subjectKind="PROJECT" subjectId="project-barn" />,
      handlers(() => {
        throw failure("FORBIDDEN", "Forbidden");
      }),
    );
    fireEvent.click(screen.getByRole("button", { name: "Share to feed" }));
    fireEvent.change(screen.getByLabelText("Add a note (optional)"), {
      target: { value: "Hello" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Share" }));

    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toBe(
      "You can share this once you are on its team.",
    );
    expect(
      screen.getByLabelText<HTMLTextAreaElement>("Add a note (optional)").value,
    ).toBe("Hello");
  });

  it("is absent when the page already knows the viewer is not on the team", () => {
    renderWithTrpcEdge(
      <ShareToFeedButton
        subjectKind="PROJECT"
        subjectId="project-barn"
        canShare={false}
      />,
      {},
    );
    expect(screen.queryByRole("button", { name: "Share to feed" })).toBeNull();
  });
});
