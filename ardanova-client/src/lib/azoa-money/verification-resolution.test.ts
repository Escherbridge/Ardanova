import { describe, expect, it } from "vitest";
import {
  describeMemberVerification,
  resolveMemberVerificationInput,
} from "./verification-status";

const vendorPending = "PendingVendorCredentials";

describe("verification card state from the account read", () => {
  it.each([
    [
      "Approved + test",
      { kycStatus: "Approved", isTestVerification: true },
      vendorPending,
      "test_verification",
    ],
    [
      "Approved + vendor",
      { kycStatus: "Approved", verificationSource: "vendor" },
      vendorPending,
      "verified",
    ],
    [
      "Approved, wallet not ready",
      {
        kycStatus: "Approved",
        isTestVerification: true,
        unavailableReason: "WALLET_NOT_READY",
      },
      undefined,
      "test_verification",
    ],
    ["Pending", { kycStatus: "Pending" }, undefined, "in_progress"],
    ["Rejected", { kycStatus: "Rejected" }, undefined, "needs_attention"],
    ["read failed", null, undefined, "unconfirmed"],
    [
      "not started, wallet not ready",
      { kycStatus: "Unknown", unavailableReason: "WALLET_NOT_READY" },
      undefined,
      "unconfirmed",
    ],
    [
      "not started, vendor not connected",
      { kycStatus: "Unknown" },
      vendorPending,
      "unconfirmed",
    ],
  ])("%s", (_name, read, sessionStatus, state) => {
    const { input } = resolveMemberVerificationInput({
      read,
      sessionStatus,
      accountKycStatus: sessionStatus,
    });
    expect(describeMemberVerification(input).state).toBe(state);
  });

  it("an Approved account never reads as provider-not-connected", () => {
    expect(
      resolveMemberVerificationInput({
        read: { kycStatus: "Approved", isTestVerification: true },
        sessionStatus: vendorPending,
        accountKycStatus: vendorPending,
      }).providerNotConnected,
    ).toBe(false);
  });
});
