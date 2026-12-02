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
      "not_started",
    ],
    [
      "unlinked, vendor unavailable (link action still offered)",
      null,
      vendorPending,
      "not_started",
    ],
    [
      "not started, vendor not connected",
      { kycStatus: "Unknown" },
      vendorPending,
      "not_started",
    ],
  ])("%s", (_name, read, sessionStatus, state) => {
    const { input } = resolveMemberVerificationInput({
      read,
      sessionStatus,
      accountKycStatus: sessionStatus,
    });
    expect(describeMemberVerification(input).state).toBe(state);
  });

  it("flags the vendor unavailable without turning the card into a failure", () => {
    const resolved = resolveMemberVerificationInput({
      read: { kycStatus: "Unknown" },
      sessionStatus: vendorPending,
    });
    expect(resolved.providerNotConnected).toBe(true);
    expect(describeMemberVerification(resolved.input).action).toBe("start");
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
