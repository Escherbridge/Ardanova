// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { VerificationScreen, WithdrawScreen } from "./screens";

const edge = vi.hoisted(() => ({
  kycStatus: "Unknown",
  session: null as null | Record<string, unknown>,
  eligible: true,
}));
vi.mock("next-auth/react", () => ({
  useSession: () => ({
    data: { user: { id: "ada" } },
    status: "authenticated",
  }),
}));
vi.mock("next/navigation", () => ({
  useSearchParams: () => new URLSearchParams(),
}));
// Network edge: tRPC. The node's account read and Identomat session are the only varying answers.
vi.mock("~/trpc/react", () => {
  const read = (data: unknown) => () => ({
    data,
    error: null,
    isLoading: false,
    isFetching: false,
    isPending: false,
    refetch: () => Promise.resolve({}),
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
                  kycStatus: edge.kycStatus,
                  identityReady: true,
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
        {
          get: (_target, name) => ({
            useQuery:
              name === "identomatSession"
                ? () => read(edge.session)()
                : name === "handoffEligibility"
                  ? () =>
                      read({
                        eligible: edge.eligible,
                        setupStep: edge.eligible ? null : "account",
                      })()
                  : read(undefined),
            useMutation: mutation,
          }),
        },
      ),
    },
  };
});

beforeEach(() => {
  localStorage.clear();
  edge.kycStatus = "Unknown";
  edge.session = null;
  edge.eligible = true;
});
afterEach(cleanup);

const MACHINE_TEXT =
  /PendingVendorCredentials|IDENTOMAT|Identomat|vendor|credentials queued|UnderReview|_/iu;

describe("identity verification on /settings/verification", () => {
  it("says honestly that verification is not open yet and offers no way to start it", async () => {
    edge.kycStatus = "PendingVendorCredentials";
    edge.session = {
      provider: "Identomat",
      status: "PendingVendorCredentials",
      deferralLogged: true,
      deferredReason: "IDENTOMAT_VENDOR_CREDENTIALS_PENDING",
      deferralLoggedAt: "2026-12-01T10:00:00Z",
    };
    render(<VerificationScreen />);

    await screen.findByText(
      "Identity verification isn't available yet. Check back later.",
    );
    expect(document.body.textContent).not.toMatch(MACHINE_TEXT);
    expect(
      screen.queryByRole("button", {
        name: /start verification|resume verification|continue verification|verify your identity/iu,
      }),
    ).toBeNull();
  });

  it("hides the account's own Verify your identity button when only the session reports the provider as not connected", async () => {
    edge.kycStatus = "Unknown";
    edge.session = {
      provider: "Identomat",
      status: "PendingVendorCredentials",
      deferralLogged: true,
    };
    render(<VerificationScreen />);

    await screen.findByText(
      "Identity verification isn't available yet. Check back later.",
    );
    expect(
      screen.queryByRole("button", { name: "Verify your identity" }),
    ).toBeNull();
    expect(document.body.textContent).not.toMatch(
      /Verify your identity to add funds/,
    );
  });

  it.each([
    ["Unknown", /Verify your identity to add funds/, "Start verification"],
    ["Pending", /Your verification has started/, "Resume verification"],
    ["Rejected", /wasn't approved\. You can try again/, "Start verification"],
    ["UnderReview", /final review is open and nothing more is needed/, null],
    ["Approved", /Your identity is verified/, null],
    ["Surprise_Status_9", /We can't show your verification status/, null],
  ])(
    "%s gets one plain sentence and the right next step",
    async (status, sentence, action) => {
      edge.session =
        status === "Unknown"
          ? null
          : { provider: "Identomat", status, deferralLogged: false };
      render(<VerificationScreen />);

      const heading = await screen.findByRole("heading", {
        name: "Identity verification",
      });
      const card = heading.closest("section")!;
      expect(card.textContent).toMatch(sentence);
      expect(card.textContent).not.toMatch(MACHINE_TEXT);
      const buttons = Array.from(card.querySelectorAll("button")).map(
        (button) => button.textContent,
      );
      if (action) expect(buttons).toContain(action);
      else expect(buttons).not.toContain("Start verification");
    },
  );
});

describe("a blocked member on /portfolio/withdraw", () => {
  it("is shown the next step and exactly one link to account verification", async () => {
    edge.eligible = false;
    render(<WithdrawScreen />);

    await screen.findByText(/Finish account setup first/);
    const verificationLinks = screen
      .getAllByRole("link")
      .filter((link) =>
        link.getAttribute("href")?.startsWith("/settings/verification"),
      );
    expect(verificationLinks).toHaveLength(1);
  });
});
