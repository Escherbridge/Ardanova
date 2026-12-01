// @vitest-environment jsdom
import { cleanup, fireEvent, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";

import { FieldNoteComposer } from "./field-note-composer";
import { IntroduceYourself } from "./introduce-yourself";
import { renderWithTrpcEdge, type EdgeHandler } from "./trpc-test-edge";

afterEach(cleanup);

const dismissals = (calls: { path: string }[]) =>
  calls.filter((call) => call.path === "feed.dismissIntro");

function renderIntro(
  intro: EdgeHandler,
  extra: Record<string, EdgeHandler> = {},
) {
  return renderWithTrpcEdge(
    <>
      <IntroduceYourself enabled />
      <FieldNoteComposer author={{ id: "user-ada", name: "Ada Lovelace" }} />
    </>,
    {
      "feed.intro": intro,
      "feed.dismissIntro": () => ({}),
      "project.getMyMemberships": () => [],
      "guild.getMyMemberships": () => [],
      ...extra,
    },
  );
}

describe("Introduce yourself", () => {
  it("shows one quiet card only when the server says to", async () => {
    renderIntro(() => ({ show: true }));
    await screen.findByRole("heading", { name: "Introduce yourself" });
    screen.getByRole("button", { name: "Write an introduction" });
    screen.getByRole("button", { name: "Not now" });
  });

  it("shows nothing when the server says not to, while it is loading, or when it fails", async () => {
    const quiet = renderIntro(() => ({ show: false }));
    await waitFor(() =>
      expect(quiet.calls.some((call) => call.path === "feed.intro")).toBe(true),
    );
    expect(
      screen.queryByRole("heading", { name: "Introduce yourself" }),
    ).toBeNull();
    cleanup();

    // Loading: the answer never arrives.
    renderIntro(() => new Promise(() => undefined));
    expect(
      screen.queryByRole("heading", { name: "Introduce yourself" }),
    ).toBeNull();
    cleanup();

    // Failing, which is also what a router that does not have the procedure yet looks like.
    const failing = renderIntro(() => {
      throw new Error("No procedure found on path feed.intro");
    });
    await waitFor(() =>
      expect(failing.calls.some((call) => call.path === "feed.intro")).toBe(
        true,
      ),
    );
    expect(
      screen.queryByRole("heading", { name: "Introduce yourself" }),
    ).toBeNull();
  });

  it("Not now retires the card for good", async () => {
    const { calls } = renderIntro(() => ({ show: true }));
    await screen.findByRole("heading", { name: "Introduce yourself" });

    fireEvent.click(screen.getByRole("button", { name: "Not now" }));

    expect(
      screen.queryByRole("heading", { name: "Introduce yourself" }),
    ).toBeNull();
    await waitFor(() => expect(dismissals(calls)).toHaveLength(1));
  });

  it("Write an introduction opens the composer on the introduction and retires the card", async () => {
    const { calls } = renderIntro(() => ({ show: true }));
    await screen.findByRole("heading", { name: "Introduce yourself" });

    fireEvent.click(
      screen.getByRole("button", { name: "Write an introduction" }),
    );

    const group = await screen.findByRole("radiogroup", {
      name: "What are you posting",
    });
    expect(
      group.querySelector('[role="radio"][aria-checked="true"]')?.textContent,
    ).toBe("Introduction");
    expect(
      screen.queryByRole("heading", { name: "Introduce yourself" }),
    ).toBeNull();
    await waitFor(() => expect(dismissals(calls)).toHaveLength(1));
  });
});
