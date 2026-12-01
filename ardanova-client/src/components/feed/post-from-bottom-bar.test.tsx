// @vitest-environment jsdom
import { useEffect, useState, type ReactNode } from "react";
import { cleanup, fireEvent, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

import { MobileBottomNav } from "../mobile-bottom-nav";
import { FieldNoteComposer } from "./field-note-composer";
import { renderWithTrpcEdge } from "./trpc-test-edge";

const navigation = vi.hoisted(() => ({
  navigate: (_path: string) => undefined as void,
  pathname: "/tasks",
}));

vi.mock("next-auth/react", () => ({ signOut: vi.fn() }));
vi.mock("next/navigation", () => ({ usePathname: () => navigation.pathname }));
// Next's client navigation: swap the page first, then push the URL from a parent effect (no hashchange ever fires).
vi.mock("next/link", () => ({
  default: ({
    href,
    onClick,
    children,
    ...rest
  }: {
    href: string;
    onClick?: (event: unknown) => void;
    children: ReactNode;
  }) => (
    <a
      href={href}
      {...rest}
      onClick={(event) => {
        onClick?.(event);
        event.preventDefault();
        navigation.navigate(href);
      }}
    >
      {children}
    </a>
  ),
}));

const author = { id: "user-ada", name: "Ada Lovelace", image: null };
const handlers = {
  "project.getMyMemberships": () => [],
  "guild.getMyMemberships": () => [],
  "task.getMyTasks": () => ({ items: [] }),
  "opportunity.getMyOpportunities": () => [],
  "event.getMyEvents": () => [],
  "governance.getMyProposals": () => [],
  "product.getByProjectId": () => [],
  "task.getAll": () => ({ items: [] }),
};

/** The app shell in miniature: the bottom bar always, the composer only on /dashboard. */
function Shell({ startAt }: { startAt: string }) {
  const [location, setLocation] = useState(startAt);
  navigation.pathname = location.split("#")[0]!;
  navigation.navigate = (href) => setLocation(href);
  useEffect(() => {
    window.history.pushState(null, "", location);
  }, [location]);
  return (
    <>
      {navigation.pathname === "/dashboard" ? (
        <FieldNoteComposer author={author} />
      ) : (
        <p>Tasks page</p>
      )}
      <MobileBottomNav user={{ id: "u", name: "Ada" }} />
    </>
  );
}

const post = () => screen.getByRole("link", { name: "Post" });
const radiogroup = () =>
  screen.findByRole("radiogroup", { name: "What are you posting" });

afterEach(() => {
  cleanup();
  window.history.replaceState(null, "", "/");
});

describe("the bottom bar's Post opens the composer", () => {
  it("from another page, through a client-side navigation to /dashboard#compose", async () => {
    window.history.replaceState(null, "", "/tasks");
    renderWithTrpcEdge(<Shell startAt="/tasks" />, handlers);

    fireEvent.click(post());

    const group = await radiogroup();
    expect(window.location.hash).toBe("#compose");
    expect(document.activeElement).toBe(
      group.querySelector('[role="radio"][tabindex="0"]'),
    );
  });

  it("when already on Home with the composer collapsed", async () => {
    window.history.replaceState(null, "", "/dashboard");
    renderWithTrpcEdge(<Shell startAt="/dashboard" />, handlers);
    await screen.findByRole("button", { name: "Post an update" });

    fireEvent.click(post());

    await radiogroup();
  });

  it("on a second tap, with #compose already in the URL and the composer open, and focus elsewhere", async () => {
    window.history.replaceState(null, "", "/dashboard#compose");
    renderWithTrpcEdge(<Shell startAt="/dashboard#compose" />, handlers);
    const group = await radiogroup();
    const firstOption = group.querySelector<HTMLElement>(
      '[role="radio"][tabindex="0"]',
    )!;
    post().focus();
    expect(document.activeElement).toBe(post());

    fireEvent.click(post());

    expect(document.activeElement).toBe(firstOption);
  });
});
