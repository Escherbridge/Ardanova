// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import PayoutsSettingsPage from "./page";

afterEach(cleanup);

describe("payouts settings", () => {
  it("is a heading, one sentence and the two actions, with no landmark of its own", () => {
    const { container } = render(<PayoutsSettingsPage />);
    expect(screen.getByRole("heading", { level: 1 }).textContent).toBe(
      "Payouts & links",
    );
    expect(container.querySelectorAll("p")).toHaveLength(1);
    expect(
      screen
        .getByRole("link", { name: "Continue to cash out" })
        .getAttribute("href"),
    ).toBe("/portfolio/withdraw");
    expect(
      screen
        .getByRole("link", { name: "Access links & statements" })
        .getAttribute("href"),
    ).toBe("/portfolio#commercial-center");
    expect(screen.queryByRole("main")).toBeNull();
  });
});
