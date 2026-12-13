// @vitest-environment jsdom
import {
  act,
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createKeyStore } from "azoa-sdk/money";
import { VerificationScreen, WithdrawScreen } from "./screens";

const edge = vi.hoisted(() => ({
  kycStatus: "Unknown",
  beginKyc: vi.fn(),
  kycResult: null as null | {
    verificationUrl?: string | null;
    developmentSimulation?: boolean;
  },
  kycError: null as null | { message?: string; data: { code: string } },
  eligible: true,
  provenance: {} as Record<string, unknown>,
  beginHandoff: vi.fn(),
  ownership: "custodial",
  available: true,
  ready: false,
  consent: "none",
  eligibilityError: false,
  beginError: null as null | { data: { code: string } },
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
// Network edge: tRPC. The node's account read and KYC start are the only varying answers.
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
                  kycReady: edge.ready,
                  walletReady: edge.ready,
                  ready: edge.ready,
                  unavailableReason: null,
                  ownership: edge.ownership,
                  consent: edge.consent,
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
              name === "verificationRead"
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
                        edge.eligibilityError
                          ? {
                              ...read(undefined)(),
                              error: new Error("unavailable"),
                              isError: true,
                            }
                          : read({
                              eligible: edge.eligible,
                              available: edge.available,
                              setupStep: edge.eligible ? null : "account",
                            })()
                    : read(undefined),
            useMutation:
              name === "beginKyc"
                ? (options: { onSuccess?: (data: unknown) => void }) => ({
                    ...mutation(),
                    // Real tRPC runs onSuccess with the node's answer.
                    mutate: (input: unknown) => {
                      edge.beginKyc(input);
                      if (edge.kycResult) options.onSuccess?.(edge.kycResult);
                    },
                    error: edge.kycError,
                  })
                : name === "createHandoff"
                ? () => ({
                    ...mutation(),
                    mutate: edge.beginHandoff,
                    error: edge.beginError,
                  })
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
  edge.beginKyc.mockReset();
  edge.kycResult = null;
  edge.kycError = null;
  edge.eligible = true;
  edge.provenance = {};
  edge.beginHandoff.mockClear();
  edge.ownership = "custodial";
  edge.available = true;
  edge.ready = false;
  edge.consent = "none";
  edge.eligibilityError = false;
  edge.beginError = null;
});
afterEach(cleanup);

const MACHINE_TEXT =
  /PendingVendorCredentials|IDENTOMAT|Identomat|vendor|credentials queued|UnderReview|_/iu;

describe("identity verification on /settings/verification", () => {
  it(
    "an unlinked member is Not started with the link path open when the node itself reports the vendor unavailable",
    async () => {
      edge.kycStatus = "PendingVendorCredentials";
      render(<VerificationScreen />);

      await screen.findByText("Not started");
      expect(screen.queryByText("Couldn't confirm right now")).toBeNull();
      expect(
        screen.queryByRole("button", { name: "Verify your identity" }),
      ).toBeNull();
      expect(
        screen.getByText("Identity verification isn't open yet."),
      ).toBeDefined();
      const link = screen.getByRole("button", {
        name: "I already have an AZOA account",
      });
      expect(link.hasAttribute("disabled")).toBe(false);
      fireEvent.click(link);
      expect(edge.beginHandoff).toHaveBeenCalledWith({
        expectedSubject: "ada",
      });
      expect(document.body.textContent).not.toMatch(MACHINE_TEXT);
    },
  );

  it("shows Test verification for an Approved test account", async () => {
    edge.kycStatus = "Approved";
    edge.provenance = {
      isTestVerification: true,
      unavailableReason: "WALLET_NOT_READY",
    };
    render(<VerificationScreen />);

    await screen.findByText("Test verification");
    expect(screen.queryByText("Couldn't confirm right now")).toBeNull();
    expect(
      screen.queryByRole("button", { name: "Verify your identity" }),
    ).toBeNull();
  });

  it.each([
    ["Unknown", /Verify your identity to add funds/, "Verify your identity"],
    ["Pending", /Continue where you left off/, "Continue verification"],
    ["Rejected", /wasn't approved\. You can try again/, "Verify your identity"],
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
      if (status !== "Unknown" && status !== "Approved")
        edge.kycStatus = status;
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
      else
        expect(buttons).not.toEqual(
          expect.arrayContaining(["Verify your identity"]),
        );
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
      screen.queryByRole("button", { name: "Verify your identity" }),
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

  it("reads a node reason on an account with no status as Not started, never printing the reason", async () => {
    edge.kycStatus = "Unknown";
    edge.provenance = { unavailableReason: "NODE_DOWN" };
    render(<VerificationScreen />);
    const card = await verificationCard();
    expect(card.textContent).toContain("Not started");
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

describe("Verify your identity starts the AZOA-owned KYC session", () => {
  const start = async () => {
    render(<VerificationScreen />);
    // The SDK's own KycStep can render an identically named button; the card's is the one under test.
    const card = await verificationCard();
    fireEvent.click(
      within(card).getByRole("button", { name: "Verify your identity" }),
    );
  };
  const assign = vi.fn();
  beforeEach(() => {
    assign.mockReset();
    vi.stubGlobal("location", { ...window.location, assign });
  });
  afterEach(() => vi.unstubAllGlobals());

  it("sends the browser to the address the node returned", async () => {
    edge.kycResult = { verificationUrl: "https://verify.node.example/s/1" };
    await start();
    expect(edge.beginKyc).toHaveBeenCalledWith({ expectedSubject: "ada" });
    expect(assign).toHaveBeenCalledWith("https://verify.node.example/s/1");
  });

  it.each([["javascript:alert(1)"], ["http://verify.node.example/s/1"]])(
    "never navigates to an address that is not https: %s",
    async (url) => {
      edge.kycResult = { verificationUrl: url };
      await start();
      await screen.findByText(/didn't return a link/u);
      expect(assign).not.toHaveBeenCalled();
    },
  );

  it("development simulation says there is no link instead of inviting a retry", async () => {
    edge.kycResult = { verificationUrl: null, developmentSimulation: true };
    await start();
    await screen.findByText(/test mode here, so there is no link/u);
    expect(document.body.textContent).not.toMatch(/Try again in a moment/u);
    expect(assign).not.toHaveBeenCalled();
  });

  // A member with no account (the service ensures it, but the node can still answer 404/409) and a
  // session that expired or was rejected (the retry is a second click that gets a fresh session).
  it.each([["NOT_FOUND"], ["CONFLICT"], ["FORBIDDEN"]])(
    "a %s refusal says to finish account setup, links there, and never prints the server's words",
    async (code) => {
      edge.kycError = {
        message: "Session ledger mismatch for row 7.",
        data: { code },
      } as never;
      await start();
      const alert = (await screen.findByText(/Finish account setup first/u)).closest(
        '[role="alert"]',
      )!;
      expect(
        within(alert as HTMLElement)
          .getByRole("link", { name: "Account setup" })
          .getAttribute("href"),
      ).toBe("/dashboard/profile");
      expect(document.body.textContent).not.toMatch(/ledger|row 7/iu);
      expect(assign).not.toHaveBeenCalled();
    },
  );

  it("an expired or rejected session is retried with a second click that redirects to the fresh address", async () => {
    edge.kycStatus = "Rejected";
    edge.kycResult = { verificationUrl: "https://verify.node.example/s/2" };
    render(<VerificationScreen />);
    const card = await verificationCard();
    fireEvent.click(
      within(card).getByRole("button", { name: "Verify your identity" }),
    );
    expect(assign).toHaveBeenCalledWith("https://verify.node.example/s/2");
  });

  it("a refusal shows one actionable sentence and goes nowhere", async () => {
    edge.kycError = { data: { code: "PRECONDITION_FAILED" } };
    await start();
    expect(
      await screen.findAllByText(/Identity verification isn't open yet/u),
    ).not.toHaveLength(0);
    expect(assign).not.toHaveBeenCalled();
    expect(document.body.textContent).not.toMatch(MACHINE_TEXT);
  });
});

describe("the secure account access step on /settings/verification", () => {
  const stepHeading = () =>
    screen.queryByRole("heading", { name: "Secure account access" });
  const saveHandoff = () =>
    createKeyStore({ subject: "ada", storage: localStorage }).write(
      "member-handoff",
      "request-one",
    );

  it("is hidden for a custodial member with no saved handoff", async () => {
    render(<VerificationScreen />);
    await verificationCard();
    expect(stepHeading()).toBeNull();
  });

  it("stays for a custodial member returning with a saved handoff", async () => {
    saveHandoff();
    render(<VerificationScreen />);
    expect(
      await screen.findByRole("heading", { name: "Secure account access" }),
    ).toBeDefined();
  });

  it("is not gated for a claimed account", async () => {
    edge.ownership = "claimed";
    saveHandoff();
    render(<VerificationScreen />);
    expect(
      await screen.findByRole("heading", { name: "Secure account access" }),
    ).toBeDefined();
  });
});

describe("the secure account access step follows account state and the server's availability", () => {
  const stepHeading = () =>
    screen.queryByRole("heading", { name: "Secure account access" });
  const saveHandoff = () =>
    createKeyStore({ subject: "ada", storage: localStorage }).write(
      "member-handoff",
      "request-one",
    );

  // The step shows "Checking account access." while the account loads, so its disappearance is the sign the page has settled.
  const accountSettled = () =>
    waitFor(() =>
      expect(screen.queryByText("Checking account access.")).toBeNull(),
    );

  it("never shows for a ready account, on verification or cash-out, even with a saved handoff", async () => {
    edge.kycStatus = "Approved";
    edge.ready = true;
    edge.provenance = { verificationSource: "vendor" };
    saveHandoff();
    const verification = render(<VerificationScreen />);
    await screen.findByText(/Your account is (ready|set up)/u);
    expect(stepHeading()).toBeNull();
    verification.unmount();

    render(<WithdrawScreen />);
    // The gate's own children render only once the account is ready.
    await screen.findByText("No project holdings are available to sell.");
    await accountSettled();
    expect(stepHeading()).toBeNull();
    expect(
      screen.queryByRole("button", { name: "Continue secure setup" }),
    ).toBeNull();
  });

  it("offers cash-out setup to a member who is not ready when the server says it can complete", async () => {
    render(<WithdrawScreen />);
    expect(
      await screen.findByRole("button", { name: "Continue secure setup" }),
    ).toBeDefined();
  });

  it("offers nothing when the server says it cannot complete, and leaves the saved reference alone", async () => {
    edge.available = false;
    saveHandoff();
    const store = createKeyStore({ subject: "ada", storage: localStorage });
    const verification = render(<VerificationScreen />);
    await verificationCard();
    await accountSettled();
    expect(stepHeading()).toBeNull();
    expect(
      screen.queryByRole("button", { name: "I already have an AZOA account" }),
    ).toBeNull();
    expect(store.read("member-handoff")).toBe("request-one");
    verification.unmount();

    render(<WithdrawScreen />);
    await accountSettled();
    expect(
      screen.queryByRole("button", { name: "Continue secure setup" }),
    ).toBeNull();
  });

  it("offers the existing-account button only when the server says it can complete", async () => {
    render(<VerificationScreen />);
    expect(
      await screen.findByRole("button", {
        name: "I already have an AZOA account",
      }),
    ).toBeDefined();
  });

  it("a claimed member whose permission lapsed can renew it when the path is open", async () => {
    edge.ownership = "claimed";
    edge.consent = "none";
    render(<VerificationScreen />);
    expect(
      await screen.findByRole("heading", { name: "Secure account access" }),
    ).toBeDefined();
    expect(
      await screen.findByRole("button", { name: "Continue secure setup" }),
    ).toBeDefined();
  });

  it("a claimed member whose permission lapsed is told the truth and given support when the path is closed", async () => {
    edge.ownership = "claimed";
    edge.consent = "none";
    edge.available = false;
    render(<VerificationScreen />);
    await screen.findByText(
      /Reconnecting your account is not available right now/u,
    );
    expect(
      screen
        .getByRole("link", { name: "Contact support" })
        .getAttribute("href"),
    ).toBe("/contact");
    expect(document.body.textContent).not.toContain("secure account page");
  });

  it("a refused begin ends the offer: the sentence and support replace the retryable button", async () => {
    edge.ownership = "claimed";
    edge.consent = "none";
    edge.beginError = { data: { code: "CONFLICT" } };
    render(<VerificationScreen />);
    await screen.findByText(
      /Reconnecting your account is not available right now/u,
    );
    expect(
      screen.queryByRole("button", { name: "Continue secure setup" }),
    ).toBeNull();
    expect(screen.getByRole("link", { name: "Contact support" })).toBeDefined();
  });

  it("says it could not check, with a retry, when the eligibility read fails", async () => {
    edge.eligibilityError = true;
    saveHandoff();
    render(<VerificationScreen />);
    await screen.findByText(
      /We could not check whether account setup is open/u,
    );
    expect(screen.getByRole("button", { name: "Try again" })).toBeDefined();
  });

  it("an unverified member whose vendor is not open sees one sentence, not a promise of a few minutes", async () => {
    edge.kycStatus = "PendingVendorCredentials";
    render(<VerificationScreen />);
    const card = await verificationCard();
    expect(card.textContent).toContain("Identity verification isn't open yet.");
    expect(card.textContent).not.toContain("It takes a few minutes");
  });
});
