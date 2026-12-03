// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { ArdaBalanceCard } from "./arda-balance-card";

afterEach(cleanup);

const idle = { isLoading: false, isFetching: false, hasError: false };

describe("the ARDA balance card", () => {
  it("says ARDA is not on this network yet, calmly, before the platform unit exists", () => {
    render(
      <ArdaBalanceCard
        balance={{ platformUnitMissing: true }}
        {...idle}
        onRetry={vi.fn()}
      />,
    );
    expect(
      screen.getByText("ARDA is not available on this network yet"),
    ).toBeDefined();
    expect(screen.queryByRole("button", { name: "Try again" })).toBeNull();
    expect(document.body.textContent).not.toContain("couldn");
  });

  it("shows the number when there is a balance", () => {
    render(
      <ArdaBalanceCard
        balance={{ availableBalance: 700, balance: 900 }}
        {...idle}
        onRetry={vi.fn()}
      />,
    );
    expect(screen.getByText("700 ARDA ready to use")).toBeDefined();
  });

  it("a failed read is not a zero balance and can be retried", () => {
    const onRetry = vi.fn();
    render(
      <ArdaBalanceCard
        balance={undefined}
        isLoading={false}
        isFetching={false}
        hasError
        onRetry={onRetry}
      />,
    );
    expect(document.body.textContent).toContain("This is not a zero balance");
    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    expect(onRetry).toHaveBeenCalledOnce();
  });
});
