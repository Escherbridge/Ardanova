// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AddFundsScreen, SellUnitsScreen, WithdrawScreen } from "./screens";

const edge = vi.hoisted(() => ({ accountStatus: vi.fn() }));
vi.mock("next-auth/react", () => ({
  useSession: () => ({
    data: { user: { id: "ada" } },
    status: "authenticated",
  }),
}));
vi.mock("next/navigation", () => ({
  useSearchParams: () => new URLSearchParams(),
}));
// Network edge: tRPC. Only the status read matters; every other call stays idle.
vi.mock("~/trpc/react", () => {
  const query = () => ({
    data: undefined,
    error: null,
    isLoading: false,
    isFetching: false,
  });
  const mutation = () => ({
    mutate: vi.fn(),
    mutateAsync: vi.fn(),
    isPending: false,
    error: null,
  });
  return {
    api: {
      useUtils: () => ({
        client: {
          money: {
            accountStatus: { query: edge.accountStatus },
            cashOutAvailability: { query: () => new Promise(() => undefined) },
          },
        },
      }),
      money: new Proxy(
        {},
        { get: () => ({ useQuery: query, useMutation: mutation }) },
      ),
    },
  };
});

const SETUP = "Verify your identity to continue.";
const accountFor = (over: Record<string, unknown>) => ({
  kycStatus: "Unknown",
  identityReady: false,
  kycReady: false,
  walletReady: false,
  ready: false,
  unavailableReason: null,
  ownership: "custodial",
  consent: "none",
  consentScopes: [],
  consentExpiresAt: null,
  ...over,
});

beforeEach(() => localStorage.clear());
afterEach(() => {
  cleanup();
  edge.accountStatus.mockReset();
});

const pages = [
  ["add-funds", AddFundsScreen],
  ["withdraw", WithdrawScreen],
  ["swap", SellUnitsScreen],
] as const;

describe.each(pages)("%s for a member", (_name, Page) => {
  it("with no account yet is told to finish setup, not that payments are unavailable", async () => {
    edge.accountStatus.mockResolvedValue(accountFor({}));
    render(<Page />);
    await screen.findByText(SETUP);
    expect(screen.queryByText(/Payments are not available/)).toBeNull();
    expect(screen.getAllByRole("link", { name: "Account setup" })).toHaveLength(
      1,
    );
  });

  it("who is verified is told to link their AZOA account, not to finish setup", async () => {
    edge.accountStatus.mockResolvedValue(
      accountFor({ kycStatus: "Approved", kycReady: true }),
    );
    render(<Page />);
    await screen.findByText("Link your AZOA account to continue.");
    expect(screen.queryByText(/Finish setting up/)).toBeNull();
    expect(screen.getAllByRole("link", { name: "Account setup" })).toHaveLength(
      1,
    );
  });

  it("whose rail is unavailable sees the reason, not the setup message", async () => {
    edge.accountStatus.mockResolvedValue(
      accountFor({ unavailableReason: "SELECTION_REQUIRED" }),
    );
    const { container } = render(<Page />);
    await screen.findByText(/Choose how you want to pay or get paid/);
    expect(container.textContent).not.toMatch(/SELECTION_REQUIRED/);
    expect(screen.queryByText(SETUP)).toBeNull();
  });

  it("with an unknown node reason sees generic words, never the raw text", async () => {
    edge.accountStatus.mockResolvedValue(
      accountFor({ unavailableReason: "SOME_NEW_CODE" }),
    );
    const { container } = render(<Page />);
    await screen.findByText(/Payments aren't available for your account/);
    expect(container.textContent).not.toMatch(/SOME_NEW_CODE/);
  });

  it("who is ready sees neither message", async () => {
    edge.accountStatus.mockResolvedValue(
      accountFor({
        ready: true,
        identityReady: true,
        kycReady: true,
        walletReady: true,
        kycStatus: "Approved",
      }),
    );
    render(<Page />);
    await vi.waitFor(() => expect(edge.accountStatus).toHaveBeenCalled());
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(screen.queryByText(SETUP)).toBeNull();
    expect(screen.queryByText(/Payments are not available/)).toBeNull();
  });
});
