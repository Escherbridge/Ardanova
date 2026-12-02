// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import ProfileSettingsPage from "./page";

// Edge: the editor and download card talk to tRPC; the header is what is under test.
vi.mock("~/components/profile/profile-editor", () => ({
  ProfileEditor: () => <div>editor</div>,
}));
vi.mock("~/components/geo/home-area-card", () => ({
  HomeAreaCard: () => <div>home area</div>,
}));
vi.mock("~/components/profile/profile-data-card", () => ({
  ProfileDataCard: () => <div>data</div>,
}));

afterEach(cleanup);

describe("profile settings header", () => {
  it("has its title, a visible rule, and no decorative cyan icon", () => {
    const { container } = render(<ProfileSettingsPage />);
    const heading = screen.getByRole("heading", { level: 1, name: "Profile" });
    expect(heading.parentElement?.className).toContain("border-border");
    expect(heading.parentElement?.className).not.toContain("white/10");
    expect(container.querySelector("svg")).toBeNull();
    expect(container.innerHTML).not.toContain("neon-cyan");
  });
});
