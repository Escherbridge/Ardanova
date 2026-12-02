// @vitest-environment jsdom
import {
  act,
  cleanup,
  fireEvent,
  render,
  screen,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { VerificationScreen, WithdrawScreen } from "./screens";

const edge = vi.hoisted(() => ({
  kycStatus: "Unknown",
  session: null as null | Record<string, unknown>,
  eligible: true,
  provenance: {} as Record<string, unknown>,
  beginHandoff: vi.fn(),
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
                : name === "verificationRead"
                  ? () =>
                      read({
                        kycStatus: edge.kycStatus,
                        ready: false,
                        kycReady: false,
                        unavailableReason: null,
                        ...edge.provenance,
                      })()
                  : name === "handoffEligibility"
                    ? () =>
                        read({
                          eligible: edge.eligible,
                          setupStep: edge.eligible ? null : "account",
                        })()
                    : read(undefined),
            useMutation:
              name === "createHandoff"
                ? () => ({ ...mutation(), mutate: edge.beginHandoff })
                : mutation,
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
  edge.provenance = {};
  edge.beginHandoff.mockClear();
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

  it("shows Test verification for an Approved test account even when the vendor session is unavailable", async () => {
    edge.kycStatus = "Approved";
    edge.provenance = {
      isTestVerification: true,
      unavailableReason: "WALLET_NOT_READY",
    };
    edge.session = {
      provider: "Identomat",
      status: "PendingVendorCredentials",
      deferralLogged: true,
    };
    render(<VerificationScreen />);

    await screen.findByText("Test verification");
    expect(screen.queryByText("Couldn't confirm right now")).toBeNull();
    expect(
      screen.queryByRole("button", { name: "Verify with AZOA" }),
    ).toBeNull();
  });

  it.each([
    ["Unknown", /Verify with AZOA to add funds/, "Verify with AZOA"],
    ["Pending", /Your verification has started/, "Verify with AZOA"],
    ["Rejected", /wasn't approved\. You can try again/, "Verify with AZOA"],
    ["UnderReview", /final review is open and nothing more is needed/, null],
    ["Approved", /Your identity is verified/, null],
    ["Surprise_Status_9", /We can't show your verification status/, null],
  ])(
    "%s gets one plain sentence and the right next step",
    async (status, sentence, action) => {
      if (status === "Approved") {
        edge.kycStatus = "Approved";
        edge.provenance = { verificationSource: "vendor" };
      }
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
      else expect(buttons).not.toContain("Verify with AZOA");
    },
  );
});

async function verificationCard() {
  const heading = await screen.findByRole("heading", {
    name: "Identity verification",
  });
  return heading.closest("section")!;
}

describe("the verification card's provenance and freshness", () => {
  it("labels an operator-attested verdict as a test verification, never as verified", async () => {
    edge.kycStatus = "Approved";
    edge.provenance = {
      isTestVerification: true,
      verificationSource: "operator-attested",
    };
    render(<VerificationScreen />);
    const card = await verificationCard();
    expect(card.textContent).toContain("Test verification");
    expect(card.textContent).not.toContain("Verified");
    expect(card.textContent).not.toMatch(/operator|attested|_/iu);
  });

  it("labels a vendor verdict as verified and offers no start", async () => {
    edge.kycStatus = "Approved";
    edge.provenance = { verificationSource: "vendor" };
    render(<VerificationScreen />);
    const card = await verificationCard();
    expect(card.textContent).toContain("Verified");
    expect(card.textContent).not.toContain("Test verification");
    expect(
      screen.queryByRole("button", { name: "Verify with AZOA" }),
    ).toBeNull();
  });

  it.each([
    ["operator-attested"],
    [null],
    [undefined],
    ["something-new"],
    ["Vendor"],
  ])(
    "an approved verdict with source %s is never shown as plain Verified",
    async (source) => {
      edge.kycStatus = "Approved";
      edge.provenance = { verificationSource: source };
      render(<VerificationScreen />);
      const card = await verificationCard();
      expect(card.textContent).toContain("Test verification");
      expect(card.textContent).not.toContain("Verified");
    },
  );

  it("does not claim Verified from the identity session alone", async () => {
    edge.kycStatus = "Unknown";
    edge.session = {
      provider: "x",
      status: "Approved",
      deferralLogged: false,
    };
    edge.provenance = { verificationSource: "vendor" };
    render(<VerificationScreen />);
    const card = await verificationCard();
    expect(card.textContent).toContain("In progress");
    expect(card.textContent).not.toContain("Verified");
  });

  it("shows the as-of time and marks it out of date after ten minutes, with a refresh to recover", async () => {
    vi.useFakeTimers({ toFake: ["Date", "setInterval", "clearInterval"] });
    try {
      const checkedAt = new Date("2026-12-01T10:00:00Z");
      vi.setSystemTime(new Date(checkedAt.getTime() + 60 * 1000));
      edge.kycStatus = "Approved";
      edge.provenance = {
        checkedAt: checkedAt.toISOString(),
        verificationSource: "vendor",
      };
      render(<VerificationScreen />);
      await screen.findByText(/^As of /);
      expect(screen.queryByText(/out of date/)).toBeNull();
      act(() => {
        vi.advanceTimersByTime(11 * 60 * 1000);
      });
      expect(screen.getByText(/out of date/)).toBeTruthy();
      expect(screen.getByRole("button", { name: "Refresh" })).toBeTruthy();
    } finally {
      vi.useRealTimers();
    }
  });

  it("says it could not confirm when the node names no status and gave a reason", async () => {
    edge.kycStatus = "Unknown";
    edge.provenance = { unavailableReason: "NODE_DOWN" };
    render(<VerificationScreen />);
    const card = await verificationCard();
    expect(card.textContent).toContain("Couldn't confirm right now");
    expect(card.textContent).not.toContain("Verified");
    expect(document.body.textContent).not.toContain("NODE_DOWN");
  });

  it("starts the existing-account path from its own button", async () => {
    render(<VerificationScreen />);
    fireEvent.click(
      await screen.findByRole("button", {
        name: "I already have an AZOA account",
      }),
    );
    expect(edge.beginHandoff).toHaveBeenCalledWith({ expectedSubject: "ada" });
  });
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
