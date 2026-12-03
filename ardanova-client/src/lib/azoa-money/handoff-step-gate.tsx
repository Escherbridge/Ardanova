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

/** A custodial member verifies inside ArdaNova; the node-handoff step shows only after they choose "I already have an AZOA account" or while a saved handoff exists. */
export function HandoffStepUnlessCustodial({ chosen }: { chosen: boolean }) {
  const account = useCustodialAccount();
  const { keyStore } = useMoneyContext();
  if (
    account.account?.ownership === "custodial" &&
    !chosen &&
    !hasSavedHandoff(keyStore)
  )
    return null;
  return <AccountAccessStep />;
}
