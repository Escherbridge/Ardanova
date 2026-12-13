"use client";
import { useEffect, useState } from "react";
import { ardaMoneySlots } from "./slots";
import {
  isVerificationStale,
  type MemberVerification,
} from "./verification-status";

const { Button, Card } = ardaMoneySlots;

/** How often the stale marker re-checks the clock. */
const CLOCK_TICK_MS = 30 * 1000;

function useNow(): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), CLOCK_TICK_MS);
    return () => clearInterval(timer);
  }, []);
  return now;
}

function asOfText(checkedAt: string | null | undefined): string | null {
  const checked = checkedAt ? new Date(checkedAt) : null;
  if (!checked || Number.isNaN(checked.getTime())) return null;
  return checked.toLocaleTimeString([], { hour: "numeric", minute: "2-digit" });
}

/** The member's verification status, one primary "Verify your identity" action and an "as of" time that goes stale after ten minutes. */
export function IdentityVerification({
  verification,
  checkedAt,
  busy,
  vendorUnavailable = false,
  existingAccountAvailable = false,
  onStart,
  onRefresh,
  onExistingAccount,
}: {
  verification: MemberVerification;
  /** When the node last answered; shown as "as of" and marked out of date after ten minutes. */
  checkedAt?: string | null;
  busy: boolean;
  /** The identity vendor is not connected: the start button is replaced by one sentence; linking an existing account still works. */
  vendorUnavailable?: boolean;
  /** The server says an existing-account handoff can complete; otherwise that button is not offered. */
  existingAccountAvailable?: boolean;
  onStart: () => void;
  onRefresh: () => void;
  onExistingAccount: () => void;
}) {
  const now = useNow();
  const asOf = asOfText(checkedAt);
  const stale = isVerificationStale(checkedAt, now);
  const canStart = verification.action !== "none";
  // Start and resume are the same node call; it returns the session's own address (see AGENTS.md).
  const sentence =
    canStart && vendorUnavailable
      ? "Identity verification isn't open yet."
      : verification.sentence;
  return (
    <Card title="Identity verification">
      <p className="font-mono text-base font-semibold">{verification.label}</p>
      <p role="status">{sentence}</p>
      {asOf ? (
        <p className="text-muted-foreground text-sm">
          As of {asOf}
          {stale ? <span className="text-warning"> (out of date)</span> : null}
        </p>
      ) : null}
      <div className="flex flex-wrap gap-2">
        {canStart && !vendorUnavailable ? (
          <Button onClick={onStart} disabled={busy}>
            {verification.action === "resume"
              ? "Continue verification"
              : "Verify your identity"}
          </Button>
        ) : null}
        {canStart && existingAccountAvailable ? (
          <Button
            variant="secondary"
            onClick={onExistingAccount}
            disabled={busy}
          >
            I already have an AZOA account
          </Button>
        ) : null}
        <Button variant="secondary" onClick={onRefresh} disabled={busy}>
          Refresh
        </Button>
      </div>
    </Card>
  );
}
