// @vitest-environment jsdom
import {
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";

import { MobileBottomNav } from "./mobile-bottom-nav";
import { WorkspaceNavigation } from "./app-sidebar";

let currentPath = "/tasks";
vi.mock("next/navigation", () => ({ usePathname: () => currentPath }));
vi.mock("next-auth/react", () => ({ signOut: vi.fn() }));

const railLabels = [
  "Home",
  "Tasks",
  "Chats",
  "Projects",
  "Opportunities",
  "Guilds",
  "People",
  "Events",
  "Governance",
  "Portfolio",
];

describe("MobileBottomNav", () => {
  it("offers Home, Tasks, Post, Chats, Menu in order, marks the current page, and Post lands on the feed composer", () => {
    currentPath = "/tasks";
    render(<MobileBottomNav user={{ id: "u", name: "Bea" }} />);

    const bar = screen.getByRole("navigation", { name: "Quick navigation" });
    const targets = [
      ...within(bar).getAllByRole("link"),
      ...within(bar).getAllByRole("button"),
    ].sort((first, second) =>
      first.compareDocumentPosition(second) & Node.DOCUMENT_POSITION_FOLLOWING
        ? -1
        : 1,
    );
    expect(targets.map((target) => target.textContent)).toEqual([
      "Home",
      "Tasks",
      "Post",
      "Chats",
      "Menu",
    ]);
    expect(
      within(bar).getByRole("link", { name: "Post" }).getAttribute("href"),
    ).toBe("/dashboard#compose");
    expect(
      within(bar)
        .getByRole("link", { name: "Tasks" })
        .getAttribute("aria-current"),
    ).toBe("page");
    expect(
      within(bar)
        .getByRole("link", { name: "Home" })
        .getAttribute("aria-current"),
    ).toBeNull();
    for (const target of targets) {
      expect(target.className).toContain("min-h-12");
    }
    expect(bar.className).toContain("env(safe-area-inset-bottom)");
  });

  it("Menu opens the workspace sheet on Home; Escape closes it and returns focus to Menu", async () => {
    currentPath = "/tasks";
    render(<MobileBottomNav user={{ id: "u", name: "Bea" }} />);
    const menu = screen.getByRole("button", { name: "Menu" });

    fireEvent.click(menu);

    const primary = await screen.findByRole("navigation", {
      name: "Primary workspace navigation",
    });
    const links = within(primary).getAllByRole("link");
    expect(links.map((link) => link.textContent)).toEqual(railLabels);
    await waitFor(() => expect(document.activeElement).toBe(links[0]));
    // Only one navigation carries the primary name while the sheet is open.
    expect(
      screen.getAllByRole("navigation", {
        name: "Primary workspace navigation",
      }),
    ).toHaveLength(1);

    fireEvent.keyDown(document.activeElement ?? document.body, {
      key: "Escape",
    });

    await waitFor(() =>
      expect(
        screen.queryByRole("navigation", {
          name: "Primary workspace navigation",
        }),
      ).toBeNull(),
    );
    await waitFor(() => expect(document.activeElement).toBe(menu));
  });
});

describe("WorkspaceNavigation rail", () => {
  it("lists one ordered set with Home as a normal item, current page marked, admin entry gated", () => {
    currentPath = "/dashboard";
    const { rerender } = render(
      <WorkspaceNavigation user={{ role: "INDIVIDUAL" }} />,
    );

    const primary = screen.getByRole("navigation", {
      name: "Primary workspace navigation",
    });
    const labels = within(primary)
      .getAllByRole("link")
      .map((link) => link.textContent);
    expect(labels).toEqual(railLabels);
    expect(
      within(primary)
        .getByRole("link", { name: "Home" })
        .getAttribute("aria-current"),
    ).toBe("page");
    expect(
      screen.queryByRole("link", { name: "Identity operations" }),
    ).toBeNull();
    expect(
      within(screen.getByRole("navigation", { name: "Workspace utilities" }))
        .getAllByRole("link")
        .map((link) => link.textContent),
    ).toEqual(["Studio", "Settings"]);

    rerender(<WorkspaceNavigation user={{ role: "ADMIN" }} />);
    expect(
      screen
        .getByRole("link", { name: "Identity operations" })
        .getAttribute("href"),
    ).toBe("/admin/kyc");
  });
});
