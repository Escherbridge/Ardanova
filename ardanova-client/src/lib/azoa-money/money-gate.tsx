"use client";
import type { ComponentProps } from "react";
import { MoneyGate, useCustodialAccount } from "azoa-sdk/react";
import { ardaMoneySlots } from "./slots";
import { VERIFICATION_UNAVAILABLE_SENTENCE } from "./verification-status";

export const SETUP_NEEDED_MESSAGE =
  "Finish setting up your account to continue.";

/** SDK gate, except a not-ready account with no unavailableReason is setup-needed (see AGENTS.md). */
export function ArdaMoneyGate(props: ComponentProps<typeof MoneyGate>) {
  const { gate, account, refusal } = useCustodialAccount();
  const setupNeeded =
    gate === "unavailable" &&
    refusal === null &&
    account !== null &&
    !account.ready &&
    !account.unavailableReason;
  // The identity provider is not connected: an operator condition, so no Start action (SDK would offer one).
  if (
    account?.kycStatus === "PendingVendorCredentials" &&
    refusal === null &&
    (gate === "setup" || gate === "unavailable")
  ) {
    const { Alert } = ardaMoneySlots;
    return <Alert tone="info">{VERIFICATION_UNAVAILABLE_SENTENCE}</Alert>;
  }
  if (setupNeeded) {
    const { Alert } = ardaMoneySlots;
    return <Alert tone="info">{SETUP_NEEDED_MESSAGE}</Alert>;
  }
  return <MoneyGate {...props} />;
}
