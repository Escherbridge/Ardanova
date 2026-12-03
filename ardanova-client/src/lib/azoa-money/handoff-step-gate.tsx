"use client";
import { useCustodialAccount, useMoneyContext } from "azoa-sdk/react";
import { AccountAccessStep } from "./access-step";

const SAVED_HANDOFF = /^[A-Za-z0-9-]{1,128}$/u;

function hasSavedHandoff(keyStore: { read: (key: string) => string | null }) {
  try {
    const saved = keyStore.read("member-handoff");
    return saved !== null && SAVED_HANDOFF.test(saved);
  } catch {
    return false;
  }
}

/**
 * The one place the "Secure account access" step is mounted. A ready account never sees it; a custodial member
 * sees it only after choosing "I already have an AZOA account" or while a saved handoff exists (cash-out setup is
 * always eligible). Whether the path can complete at all is the step's own server-backed check.
 */
export function AccountAccessGate({
  chosen = false,
  payout = false,
  onApproved,
}: {
  chosen?: boolean;
  payout?: boolean;
  onApproved?: () => void;
}) {
  const account = useCustodialAccount();
  const { keyStore } = useMoneyContext();
  if (account.gate === "ready") return null;
  if (
    !payout &&
    account.account?.ownership === "custodial" &&
    !chosen &&
    !hasSavedHandoff(keyStore)
  )
    return null;
  return <AccountAccessStep payout={payout} onApproved={onApproved} />;
}
