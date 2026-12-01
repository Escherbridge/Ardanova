// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { OpenCashOutCheck } from "./open-cash-out";

const edge = vi.hoisted(() => ({
  rows: [] as unknown[],
  refetch: vi.fn(),
  voidTouched: vi.fn(),
  fetching: false,
}));
vi.mock("next-auth/react", () => ({
  useSession: () => ({ data: { user: { id: "ada" } } }),
}));
// Network edge: tRPC. Touching voidCashOut at all is recorded: a re-check must never reach it.
vi.mock("~/trpc/react", () => ({
  api: {
    money: {
      cashOutHistory: {
        useQuery: () => ({
          data: edge.rows,
          refetch: edge.refetch,
          isFetching: edge.fetching,
          error: null,
        }),
      },
      get voidCashOut() {
        edge.voidTouched();
        return { useMutation: () => ({ mutate: edge.voidTouched }) };
      },
    },
  },
}));

const row = (over: Record<string, unknown>) => ({
  id: "i1",
  status: "Pending",
  statusMessage:
    "We are confirming this cash-out. Nothing more is needed from you.",
  amountMinorUnits: 500,
  currencyCode: "USD",
  requestedAt: "2027-01-10T12:00:00Z",
  paidAt: null,
  reversedAt: null,
  requestKey: "saved-key",
  intentState: "pending",
  needsReview: false,
  ...over,
});

describe("OpenCashOutCheck", () => {
  beforeEach(() => {
    edge.rows = [];
    edge.fetching = false;
    edge.refetch.mockReset();
    edge.voidTouched.mockReset();
  });
  afterEach(cleanup);

  it("re-reads the cash-out status and never voids it", () => {
    edge.rows = [row({})];
    render(<OpenCashOutCheck />);

    expect(screen.getByRole("status").textContent).toContain(
      "We are confirming this cash-out",
    );
    fireEvent.click(screen.getByRole("button", { name: "Check again" }));

    expect(edge.refetch).toHaveBeenCalledTimes(1);
    expect(edge.voidTouched).not.toHaveBeenCalled();
  });

  it("disables the check while one is in flight", () => {
    edge.rows = [row({})];
    edge.fetching = true;
    render(<OpenCashOutCheck />);

    expect(
      screen
        .getByRole("button", { name: "Check again" })
        .hasAttribute("disabled"),
    ).toBe(true);
  });

  it.each([
    ["one that support must resolve", row({ needsReview: true })],
    ["one that already finished", row({ intentState: "paid" })],
    ["a legacy cash-out with no saved key", row({ requestKey: null })],
  ])("offers nothing for %s", (_label, finished) => {
    edge.rows = [finished];
    const { container } = render(<OpenCashOutCheck />);

    expect(container.textContent).toBe("");
  });
});
