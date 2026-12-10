// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

import { TreasuryBuckets } from "./treasury-buckets";
import { TreasuryTransactionLog } from "./treasury-transaction-log";

afterEach(cleanup);

describe("TreasuryBuckets", () => {
  it("uses responsive stacking grids for 375px viewports and desktop 3-column layout", () => {
    const { container } = render(
      <TreasuryBuckets
        indexFundUsd={5500}
        liquidReserveUsd={3000}
        operationsUsd={1500}
        totalUsd={10000}
        ardaSupply={1000}
        ardaValueUsd={10}
      />,
    );

    const threeColGrids = container.querySelectorAll(".grid.grid-cols-1");
    expect(threeColGrids.length).toBe(2);
    expect(threeColGrids[0]?.className).toContain("md:grid-cols-3");
    expect(threeColGrids[1]?.className).toContain("sm:grid-cols-3");
    expect(container.innerHTML).not.toContain("border-white/");
  });
});

describe("TreasuryTransactionLog", () => {
  it("exposes an accessible name on the filter combobox and wraps the wide table in overflow-x-auto", () => {
    render(
      <TreasuryTransactionLog
        transactions={[
          {
            id: "tx-1",
            type: "FUNDING_INFLOW",
            amountUsd: 500,
            description: "Initial seed",
            createdAt: "2026-01-15T12:00:00Z",
          },
        ]}
        filterType="ALL"
        onFilterChange={vi.fn()}
      />,
    );

    const filterCombobox = screen.getByRole("combobox", {
      name: "Filter transactions by type",
    });
    expect(filterCombobox).toBeTruthy();

    const scrollWrapper = screen.getByRole("region", {
      name: "Transaction audit log",
    });
    expect(scrollWrapper.tabIndex).toBe(0);
    expect(scrollWrapper.className).toContain("overflow-x-auto");
    expect(scrollWrapper.querySelector(".min-w-\\[640px\\]")).toBeTruthy();
    expect(screen.getByText("Initial seed")).toBeTruthy();
  });

  it("renders empty state outside the min-w-[640px] table container", () => {
    const { container } = render(
      <TreasuryTransactionLog
        transactions={[]}
        filterType="ALL"
        onFilterChange={vi.fn()}
      />,
    );

    const emptyText = screen.getByText("No transactions found");
    expect(emptyText.closest(".min-w-\\[640px\\]")).toBeNull();
    expect(container.querySelector(".overflow-x-auto")).toBeTruthy();
  });
});
