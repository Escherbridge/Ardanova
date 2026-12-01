"use client";
import { safeExternalUrl } from "~/lib/utils";
import { ardaMoneySlots } from "./slots";
import { describeVerificationStatus } from "./verification-status";
import type { IdentomatSessionStatus } from "./contracts";

const { Button, Card } = ardaMoneySlots;

/** One plain sentence and at most one action for the member's identity-verification session. */
export function IdentityVerification({
  status,
  session,
  busy,
  onStart,
  onRefresh,
}: {
  /** Account-level status wins when the provider is not connected; else the session's. */
  status: string;
  session: IdentomatSessionStatus | null;
  busy: boolean;
  onStart: () => void;
  onRefresh: () => void;
}) {
  const copy = describeVerificationStatus(status);
  const launchUrl = safeExternalUrl(
    session?.verificationUrl ?? session?.signedAccessUrl,
  );
  const expiresAt = session?.expiresAt ? new Date(session.expiresAt) : null;
  return (
    <Card title="Identity verification">
      <p role="status">{copy.sentence}</p>
      {expiresAt &&
      !Number.isNaN(expiresAt.getTime()) &&
      copy.action !== "none" ? (
        <p className="text-muted-foreground text-sm">
          This session expires {expiresAt.toLocaleString()}.
        </p>
      ) : null}
      <div className="flex flex-wrap gap-2">
        {copy.action !== "none" ? (
          <Button onClick={onStart} disabled={busy}>
            {copy.action === "resume"
              ? "Resume verification"
              : "Start verification"}
          </Button>
        ) : null}
        <Button variant="secondary" onClick={onRefresh} disabled={busy}>
          Check status
        </Button>
        {launchUrl && copy.action !== "none" ? (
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
