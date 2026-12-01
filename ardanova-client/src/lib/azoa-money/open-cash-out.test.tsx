// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { OpenCashOutCheck } from "./open-cash-out";

const edge = vi.hoisted(() => ({
  rows: [] as unknown[],
  mutate: vi.fn(),
  outcome: undefined as unknown,
}));
vi.mock("next-auth/react", () => ({
  useSession: () => ({ data: { user: { id: "ada" } } }),
}));
// Network edge: tRPC. The history rows and the void call are the only things the notice touches.
vi.mock("~/trpc/react", () => ({
  api: {
    money: {
      cashOutHistory: {
        useQuery: () => ({ data: edge.rows, refetch: vi.fn() }),
      },
      voidCashOut: {
        useMutation: () => ({
          mutate: edge.mutate,
          isPending: false,
          error: null,
          data: edge.outcome,
        }),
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
    edge.outcome = undefined;
    edge.mutate.mockReset();
  });
  afterEach(cleanup);

  it("offers a check for the member's own open cash-out, using that cash-out's saved key", () => {
    edge.rows = [row({})];
    render(<OpenCashOutCheck />);

    expect(screen.getByRole("status").textContent).toContain(
      "We are confirming this cash-out",
    );
    fireEvent.click(screen.getByRole("button", { name: "Check again" }));

    expect(edge.mutate).toHaveBeenCalledWith({
      expectedSubject: "ada",
      requestKey: "saved-key",
    });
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

  it("says plainly that a voided request was not sent", () => {
    edge.outcome = { outcome: "voided" };
    render(<OpenCashOutCheck />);

    expect(screen.getByRole("status").textContent).toBe(
      "It was not sent. You can start a new cash-out.",
    );
  });
});
