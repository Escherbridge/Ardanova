// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { CommercialCenter } from "./commercial-center";

const deferral = {
  id: "d1",
  provider: "BalanceRail",
  capability: "live-bank-payout",
  reasonCode: "LIVE_BANK_PAYOUT_CREDENTIALS_PENDING",
  message: "LIVE_BANK_PAYOUT_CREDENTIALS_PENDING",
  loggedAt: "2026-12-02T00:00:00Z",
  status: "deferred",
};

// Network edge: tRPC. Only the deferrals read has data.
vi.mock("~/trpc/react", () => {
  const query = (data: unknown) => () => ({
    data,
    error: null,
    isLoading: false,
    refetch: vi.fn(),
  });
  const mutation = () => ({ mutateAsync: vi.fn(), isPending: false });
  return {
    api: {
      money: new Proxy(
        {},
        {
          get: (_target, name) => ({
            useQuery: query(name === "deferrals" ? [deferral] : []),
            useMutation: mutation,
          }),
        },
      ),
    },
  };
});

afterEach(cleanup);

describe("CommercialCenter", () => {
  it("tells the member in plain words and never prints the operator code or provider", () => {
    const { container } = render(<CommercialCenter expectedSubject="ada" />);
    expect(
      screen.getByText("Bank payouts aren't available yet. Check back later."),
    ).toBeTruthy();
    expect(container.textContent).not.toMatch(
      /LIVE_BANK_PAYOUT|BalanceRail|live-bank-payout/,
    );
  });
});
