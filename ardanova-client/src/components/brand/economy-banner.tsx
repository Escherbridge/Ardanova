import Link from "next/link";

import { EconomyStatus } from "~/components/brand/economy-status";
import { Badge } from "~/components/ui/badge";
import type { EconomyMode } from "~/lib/health/economy-mode";

/** Home legal-boundary block; the one-line economy status shows unless the backend reports "live". */
export function EconomyBanner({ mode }: { mode: EconomyMode }) {
  const live = mode === "live";

  return (
    <div className="grid gap-5 border-x border-b border-black/70 p-6 md:grid-cols-[auto_1fr] md:items-center md:p-8">
      <Badge variant="warning">
        {live ? "Legal boundary" : "Sandbox & legal boundary"}
      </Badge>
      <div className="text-muted-foreground max-w-4xl space-y-3 text-sm leading-relaxed">
        <EconomyStatus mode={mode} />
        <p>
          {live ? null : (
            <>
              Balances, unit counts, and funding records are bookkeeping inside
              the workspace, not a payment and not a transfer of property.{" "}
            </>
          )}
          Platform records do not automatically create legal ownership, equity,
          or payment rights—project agreements, participant review, and
          governing Idaho law determine their effect. A recorded vote does not,
          by itself, move funds, change who is a member, or rewrite a
          project&apos;s terms.
        </p>
        <p className="flex flex-wrap gap-x-4 gap-y-1">
          <Link
            className="underline underline-offset-4"
            href="/patterns/a-record-is-not-a-right"
          >
            Pattern: A record is not a right
          </Link>
          <a
            className="underline underline-offset-4"
            href="https://azoa.ardanova.com/workflows"
          >
            Inspect workflow execution on AZOA
          </a>
        </p>
      </div>
    </div>
  );
}
