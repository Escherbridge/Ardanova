// @vitest-environment jsdom
import { cleanup, fireEvent, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

import {
  IN_PROCESS_SERVER_ENV,
  fakeDotNetApi,
  renderOverRouter,
} from "~/components/notifications/dotnet-test-edge";

import { FieldNoteComposer } from "./field-note-composer";

vi.mock("server-only", () => ({}));
vi.mock("~/server/auth", () => ({
  auth: async () => ({
    expires: "2099-01-01T00:00:00Z",
    user: { id: "user-ada", role: "INDIVIDUAL" },
  }),
}));

for (const [name, value] of Object.entries(IN_PROCESS_SERVER_ENV)) {
  vi.stubEnv(name, value);
}
const { createTRPCContext, createTRPCRouter } = await import(
  "~/server/api/trpc"
);
const router = createTRPCRouter({
  feed: (await import("~/server/api/routers/feed")).feedRouter,
  project: (await import("~/server/api/routers/project")).projectRouter,
  guild: (await import("~/server/api/routers/guild")).guildRouter,
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

/** The real feed router and API client over a fake .NET edge: what the composer shows after each answer. */
function postUpdateAgainst(
  publish: () => {
    status?: number;
    body?: unknown;
    headers?: Record<string, string>;
  },
) {
  const dotNet = fakeDotNetApi({
    "GET /api/projects/mine": () => ({ body: [] }),
    "GET /api/guilds/mine": () => ({ body: [] }),
    "POST /api/feed/items": publish,
    "GET /api/feed": () => ({ body: { items: [], nextCursor: null } }),
    "GET /api/feed/new-since": () => ({ body: { count: 0, capped: false } }),
  });
  vi.stubGlobal("fetch", dotNet.fetch);
  renderOverRouter(
    <FieldNoteComposer author={{ id: "user-ada", name: "Ada Lovelace" }} />,
    router,
    createTRPCContext,
  );
  fireEvent.click(screen.getByRole("button", { name: "Post an update" }));
  fireEvent.change(screen.getByRole("textbox", { name: "Your update" }), {
    target: { value: "Frame is up" },
  });
  fireEvent.click(screen.getByRole("button", { name: "Post update" }));
  return dotNet;
}

describe("Publishing through the real feed router", () => {
  it("a rate-limited publish says how long to wait, from the API's Retry-After", async () => {
    postUpdateAgainst(() => ({
      status: 429,
      body: { error: "Too many posts" },
      headers: { "Retry-After": "540" },
    }));

    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toBe(
      "You've posted a lot this hour. Try again in 9 minutes.",
    );
  });

  it("a refused publish with no Retry-After still says to wait, without a number", async () => {
    postUpdateAgainst(() => ({
      status: 429,
      body: { error: "Too many posts" },
    }));

    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toBe(
      "You've posted a lot this hour. Try again in a few minutes.",
    );
  });

  it("states who can see what was posted, from the API's answer, once it lands", async () => {
    postUpdateAgainst(() => ({
      body: {
        cardId: "card-1",
        outcome: "Created",
        subjectKind: "NOTE",
        subjectId: null,
        audience: "PROJECT_MEMBERS",
      },
    }));

    await waitFor(() =>
      expect(screen.getByRole("status").textContent).toBe(
        "Posted. Visible to project members.",
      ),
    );
    expect(screen.queryByRole("alert")).toBeNull();
  });
});
