// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { ardaMoneySlots } from "./slots";

afterEach(cleanup);

const { Alert } = ardaMoneySlots;

describe("money alerts carry their tone", () => {
  it("an error is a destructive alert", () => {
    render(<Alert tone="error">Cash-out failed.</Alert>);
    const alert = screen.getByRole("alert");
    expect(alert.textContent).toBe("Cash-out failed.");
    expect(alert.className).toContain("border-destructive");
    expect(alert.className).toContain("bg-destructive/10");
  });

  it("a success is a success-tinted status, not an alert", () => {
    render(<Alert tone="success">Funds added.</Alert>);
    const status = screen.getByRole("status");
    expect(status.className).toContain("border-success");
    expect(status.className).toContain("bg-success/10");
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("a warning stays an alert with warning styling; info is a neutral status", () => {
    render(
      <>
        <Alert tone="warning">Check this.</Alert>
        <Alert tone="info">FYI.</Alert>
      </>,
    );
    expect(screen.getByRole("alert").className).toContain("border-warning");
    const info = screen.getByRole("status");
    expect(info.className).toContain("border-border");
    expect(info.className).not.toMatch(/destructive|success|warning/);
  });
});
