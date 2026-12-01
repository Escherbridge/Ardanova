"use client";

import Link from "next/link";

import { formatNoteAge } from "~/components/feed/field-note-audience";
import { QueryErrorState } from "~/components/ui/query-error-state";
import type { MarketRow } from "~/lib/contracts/market-contract";

import {
  describeEvent,
  fundingMovers,
  projectHref,
  recentMilestones,
} from "./market-format";
import { DEFAULT_MARKET_QUERY, useMarketPages } from "./use-market-pages";

const RAIL_LIMIT = 4;

/** Home rail in market mode: who gained funding marks this week and the latest milestones, from the same read as the table. */
export function MarketMovers() {
  const market = useMarketPages(DEFAULT_MARKET_QUERY);
  const rows = market.data?.pages.flatMap((page) => page.items) ?? [];
  const movers = fundingMovers(rows, RAIL_LIMIT);
  const milestones = recentMilestones(rows, RAIL_LIMIT);

  return (
    <section aria-labelledby="market-movers-heading" className="space-y-6">
      <h2
        id="market-movers-heading"
        className="border-foreground text-muted-foreground border-b-2 pb-2 font-mono text-xs font-semibold tracking-[0.08em] uppercase"
      >
        Movers and milestones
      </h2>
      {market.isPending ? (
        <p role="status" className="text-muted-foreground text-sm">
          Loading
        </p>
      ) : market.isError ? (
        <QueryErrorState
          title="Movers didn't load"
          error={market.error}
          onRetry={() => void market.refetch()}
        />
      ) : movers.length === 0 && milestones.length === 0 ? (
        <p className="text-muted-foreground text-sm">Nothing has moved yet.</p>
      ) : (
        <>
          <RailList
            label="Funding movers"
            rows={movers}
            detail={(row) => `+${row.funding.markChange7d} points in 7 d`}
          />
          <RailList
            label="Latest milestones"
            rows={milestones}
            detail={(row) =>
              `${describeEvent(row.activity.lastEventType ?? "")}, ${formatNoteAge(row.activity.lastEventAt ?? "")}`
            }
          />
        </>
      )}
    </section>
  );
}

function RailList({
  label,
  rows,
  detail,
}: {
  label: string;
  rows: readonly MarketRow[];
  detail: (row: MarketRow) => string;
}) {
  if (rows.length === 0) return null;
  return (
    <div>
      <h3 className="label mb-1">{label}</h3>
      <ul>
        {rows.map((row) => (
          <li key={row.project.id} className="border-border border-b">
            <Link
              href={projectHref(row)}
              className="focus-visible:outline-ring block min-h-11 py-2 hover:underline focus-visible:outline-3 focus-visible:outline-offset-2"
            >
              <span className="block text-sm font-semibold">
                {row.project.name}
              </span>
              <span className="text-muted-foreground block text-xs">
                {detail(row)}
              </span>
            </Link>
          </li>
        ))}
      </ul>
    </div>
  );
}
