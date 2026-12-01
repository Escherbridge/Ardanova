"use client";

import { StateBadge } from "~/components/ui/state-badge";
import { api } from "~/trpc/react";

import { ECONOMY_NOTES } from "./market-format";

/** Which economy these numbers belong to, beside them: practice, test network, or live. */
export function EconomyNote() {
  const economy = api.market.economy.useQuery(undefined, {
    staleTime: 5 * 60_000,
  });
  const mode = economy.data?.mode ?? "unknown";
  const { label, note } = ECONOMY_NOTES[mode];

  return (
    <p
      aria-label="Economy"
      className="flex flex-wrap items-center gap-x-3 gap-y-1 text-sm"
    >
      <StateBadge tone={mode === "live" ? "neutral" : "warning"} dot>
        {label}
      </StateBadge>
      <span className="text-muted-foreground">{note}</span>
    </p>
  );
}
