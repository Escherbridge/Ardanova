"use client";
import type { ComponentProps } from "react";
import { MoneyGate, useCustodialAccount } from "azoa-sdk/react";
import { ardaMoneySlots } from "./slots";
import { describeUnavailableReason } from "./deferral-copy";
import { setupStepMessage } from "./setup-step";
import { VERIFICATION_UNAVAILABLE_SENTENCE } from "./verification-status";

/** SDK gate, except a not-ready account with no unavailableReason names its missing setup step (see AGENTS.md). */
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
  // Any node reason is shown through the closed table, never raw.
  if (
    gate === "unavailable" &&
    refusal === null &&
    account !== null &&
    !account.ready &&
    account.unavailableReason
  ) {
    const { Alert } = ardaMoneySlots;
    return (
      <Alert tone="info">
        {describeUnavailableReason(account.unavailableReason)}
      </Alert>
    );
  }
  if (setupNeeded) {
    const { Alert } = ardaMoneySlots;
    return <Alert tone="info">{setupStepMessage(account)}</Alert>;
  }
  return <MoneyGate {...props} />;
}
