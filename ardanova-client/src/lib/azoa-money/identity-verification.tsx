"use client";
import { useEffect, useState } from "react";
import { safeExternalUrl } from "~/lib/utils";
import { ardaMoneySlots } from "./slots";
import {
  isVerificationStale,
  type MemberVerification,
} from "./verification-status";
import type { IdentomatSessionStatus } from "./contracts";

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
  session,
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
  session: IdentomatSessionStatus | null;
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
  // Only the vendor's own session address; ArdaNova's signed access links lead to no page.
  const launchUrl = safeExternalUrl(session?.verificationUrl);
  const expiresAt = session?.expiresAt ? new Date(session.expiresAt) : null;
  const asOf = asOfText(checkedAt);
  const stale = isVerificationStale(checkedAt, now);
  const canStart = verification.action !== "none";
  // An in-progress verification with no vendor address cannot be resumed from here; starting again would open a second session.
  const resumeWithoutLink = verification.action === "resume" && !launchUrl;
  const sentence = resumeWithoutLink
    ? "Your verification is in progress. Refresh to see the latest status."
    : canStart && vendorUnavailable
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
      {expiresAt && !Number.isNaN(expiresAt.getTime()) && canStart ? (
        <p className="text-muted-foreground text-sm">
          This session expires {expiresAt.toLocaleString()}.
        </p>
      ) : null}
      <div className="flex flex-wrap gap-2">
        {canStart && !vendorUnavailable && !resumeWithoutLink ? (
          <Button onClick={onStart} disabled={busy}>
            Verify your identity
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
        {launchUrl && canStart ? (
          <a
            href={launchUrl}
            target="_blank"
            rel="noopener noreferrer"
            className="inline-flex min-h-11 items-center underline"
          >
            Open verification
          </a>
        ) : null}
      </div>
    </Card>
  );
}
