// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  AddFundsScreen,
  SellUnitsScreen,
  VerificationScreen,
  WithdrawScreen,
} from "./screens";

const edge = vi.hoisted(() => ({ startError: null as unknown }));
vi.mock("next-auth/react", () => ({
  useSession: () => ({
    data: { user: { id: "ada" } },
    status: "authenticated",
  }),
}));
vi.mock("next/navigation", () => ({
  useSearchParams: () => new URLSearchParams(),
}));
// Network edge: tRPC. A member with no account yet; the verification start may have failed.
vi.mock("~/trpc/react", () => {
  const query = () => ({
    data: undefined,
    error: null,
    isLoading: false,
    isFetching: false,
    refetch: () => Promise.resolve({}),
  });
  const mutation = () => ({
    mutate: vi.fn(),
    mutateAsync: vi.fn(),
    isPending: false,
    error: edge.startError,
  });
  return {
    api: {
      useUtils: () => ({
        client: {
          money: {
            accountStatus: {
              query: () =>
                Promise.resolve({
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
                }),
            },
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

beforeEach(() => {
  localStorage.clear();
  edge.startError = null;
});
afterEach(cleanup);

const screens = [
  ["add-funds", AddFundsScreen],
  ["cash-out", WithdrawScreen],
  ["sell-units", SellUnitsScreen],
  ["account setup", VerificationScreen],
] as const;

describe.each(screens)("%s screen", (_name, Screen) => {
  it("leaves the landmark to the workspace layout", async () => {
    // The authenticated layout supplies the one <main>; the screen must not add another.
    render(
      <main>
        <Screen />
      </main>,
    );
    await screen.findAllByRole("heading", { level: 1 });
    expect(document.querySelectorAll("main")).toHaveLength(1);
  });
});

describe("a failed verification start", () => {
  it("tells the member in plain words and never shows the server text", async () => {
    edge.startError = Object.assign(
      new Error("Error: Identomat 500 at /api/internal/start stack"),
      { data: { code: "INTERNAL_SERVER_ERROR" } },
    );
    render(<VerificationScreen />);
    const alert = await screen.findByText(/We couldn't start verification/);
    expect(alert.getAttribute("role")).toBe("alert");
    expect(alert.className).toContain("border-destructive");
    expect(document.body.textContent).not.toMatch(/Identomat 500|\/api\//);
  });
});
