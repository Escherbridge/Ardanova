// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { CommercialCenter } from "~/components/portfolio/commercial-center";
import { WithdrawScreen } from "./screens";

vi.mock("next-auth/react", () => ({
  useSession: () => ({
    data: { user: { id: "ada" } },
    status: "authenticated",
  }),
}));
vi.mock("next/navigation", () => ({
  useSearchParams: () => new URLSearchParams(),
}));
// Network edge: tRPC. A ready member; every list is empty.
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
            accountStatus: {
              query: () =>
                Promise.resolve({
                  kycStatus: "Approved",
                  identityReady: true,
                  kycReady: true,
                  walletReady: true,
                  ready: true,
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

afterEach(cleanup);

describe("member pages carry no access-link developer form", () => {
  it.each([
    ["withdraw", () => <WithdrawScreen />],
    [
      "portfolio commercial center",
      () => <CommercialCenter expectedSubject="ada" />,
    ],
  ] as const)(
    "%s has no target or return-address inputs",
    async (_name, page) => {
      render(page());
      await screen.findAllByRole("heading");
      await new Promise((resolve) => setTimeout(resolve, 50));
      expect(screen.queryByLabelText(/target resource/i)).toBeNull();
      expect(screen.queryByLabelText(/return url/i)).toBeNull();
      expect(
        screen.queryByRole("button", { name: /mint cash-out link/i }),
      ).toBeNull();
    },
  );
});
