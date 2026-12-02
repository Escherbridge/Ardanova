import { describe, expect, it } from "vitest";
import {
  DEFERRAL_MESSAGE,
  GENERIC_DEFERRAL_MESSAGE,
  describeDeferral,
  memberDeferralNotices,
} from "./deferral-copy";
import { setupStepMessage, type SetupStepInput } from "./setup-step";

const OPERATOR_CODES = [
  "AZOA_NODE_TRANSPORT_UNCONFIGURED",
  "IDENTOMAT_VENDOR_CREDENTIALS_PENDING",
  "IDENTOMAT_CLIENT_NOT_IMPLEMENTED",
  "LIVE_BANK_PAYOUT_CREDENTIALS_PENDING",
  "COMMERCIAL_LINK_SIGNING_KEY_FALLBACK",
];

describe("describeDeferral", () => {
  it.each(OPERATOR_CODES)("%s maps to plain words", (reasonCode) => {
    const sentence = describeDeferral({ reasonCode });
    expect(sentence).toBe(DEFERRAL_MESSAGE[reasonCode]);
    expect(sentence).not.toMatch(/[A-Z]{2,}_[A-Z]/);
    expect(sentence).not.toMatch(/Identomat|BalanceRail|credentials/i);
  });

  it.each(["SOMETHING_NEW_PENDING", "", "__proto__", "toString"])(
    "unknown code %j gets the generic text, never the raw code",
    (reasonCode) => {
      expect(describeDeferral({ reasonCode })).toBe(GENERIC_DEFERRAL_MESSAGE);
    },
  );

  it("shows each open sentence once and drops resolved entries", () => {
    const entry = (
      id: string,
      reasonCode: string,
      status: "deferred" | "resolved",
    ) => ({
      id,
      provider: "BalanceRail",
      capability: "live-bank-payout",
      reasonCode,
      message: reasonCode,
      loggedAt: "2026-12-02T00:00:00Z",
      status,
    });
    const notices = memberDeferralNotices([
      entry("1", "LIVE_BANK_PAYOUT_CREDENTIALS_PENDING", "deferred"),
      entry("2", "LIVE_BANK_PAYOUT_CREDENTIALS_PENDING", "deferred"),
      entry("3", "AZOA_NODE_TRANSPORT_UNCONFIGURED", "resolved"),
    ]);
    expect(notices).toEqual([
      DEFERRAL_MESSAGE.LIVE_BANK_PAYOUT_CREDENTIALS_PENDING,
    ]);
  });
});

describe("setupStepMessage", () => {
  const base: SetupStepInput = {
    kycStatus: "Unknown",
    identityReady: false,
    kycReady: false,
    walletReady: false,
  };
  it.each([
    ["not verified", base, "Verify your identity to continue."],
    [
      "attested but no AZOA account",
      { ...base, kycStatus: "Approved" },
      "Link your AZOA account to continue.",
    ],
    [
      "linked but wallet not ready",
      { ...base, kycStatus: "Approved", kycReady: true, identityReady: true },
      "Your wallet isn't ready yet. Check back in a few minutes.",
    ],
    [
      "everything but payout",
      {
        kycStatus: "Approved",
        kycReady: true,
        identityReady: true,
        walletReady: true,
      },
      "Set up your payout account to continue.",
    ],
  ])("%s", (_name, account, expected) => {
    expect(setupStepMessage(account)).toBe(expected);
  });
});
