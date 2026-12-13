"use client";

import { StateBadge } from "~/components/ui/state-badge";
import { api } from "~/trpc/react";

import { PAYMENTS_UNAVAILABLE } from "~/components/brand/payments-notice";
import { LIVE_ECONOMY_NOTE } from "./market-format";

/** Beside the numbers: what an offer means, shown once the economy is live. */
export function EconomyNote() {
  const economy = api.market.economy.useQuery(undefined, {
    staleTime: 5 * 60_000,
  });
  if (economy.isLoading) return null;
  if (economy.data?.mode !== "live") {
    return (
      <p aria-label="Economy" className="text-muted-foreground text-sm">
        {PAYMENTS_UNAVAILABLE}
      </p>
    );
  }
  const { label, note } = LIVE_ECONOMY_NOTE;

  return (
    <p
      aria-label="Economy"
      className="flex flex-wrap items-center gap-x-3 gap-y-1 text-sm"
    >
      <StateBadge tone="neutral" dot>
        {label}
      </StateBadge>
      <span className="text-muted-foreground">{note}</span>
    </p>
  );
}
