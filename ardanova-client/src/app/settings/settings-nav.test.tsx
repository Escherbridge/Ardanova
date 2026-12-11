// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { SettingsNav } from "./settings-nav";

vi.mock("next/navigation", () => ({
  usePathname: () => "/settings/payouts",
}));

afterEach(cleanup);

describe("settings tab strip", () => {
  it("marks the current section and draws a baseline that shows on paper", () => {
    render(<SettingsNav />);
    const nav = screen.getByRole("navigation", { name: "Settings sections" });
    expect(
      screen
        .getByRole("link", { name: "Payouts" })
        .getAttribute("aria-current"),
    ).toBe("page");
    expect(
      screen
        .getByRole("link", { name: "Profile" })
        .getAttribute("aria-current"),
    ).toBeNull();
    expect(
      screen.getByRole("link", { name: "Notifications" }).getAttribute("href"),
    ).toBe("/settings/notifications");
    expect(
      screen.getByRole("link", { name: "Agent Access" }).getAttribute("href"),
    ).toBe("/settings/agent-access");
    const strip = nav.querySelector("ul");
    expect(strip?.className).toContain("border-border");
    expect(strip?.className).not.toContain("white/10");
  });
});
