"use client";

import { useEffect, useMemo, useState } from "react";
import Link from "next/link";

import { Button } from "~/components/ui/button";
import { QueryErrorState } from "~/components/ui/query-error-state";
import {
  DEFAULT_MARKET_QUERY,
  useMarketPages,
} from "~/components/market/use-market-pages";
import type { MarketQuery } from "~/lib/contracts/market-contract";

import { EconomyNote } from "./economy-note";
import { MarketFilters } from "./market-filters";
import { MarketTable } from "./market-table";

const SEARCH_DEBOUNCE_MS = 300;

/** The token market: economy label, filters, the table and its four honest states. See ./AGENTS.md. */
export function MarketView() {
  const [query, setQuery] = useState<MarketQuery>(DEFAULT_MARKET_QUERY);
  const [search, setSearch] = useState("");

  // Free text reaches the API after a pause, not on every keystroke.
  useEffect(() => {
    const timer = setTimeout(
      () => setQuery((current) => ({ ...current, search })),
      SEARCH_DEBOUNCE_MS,
    );
    return () => clearTimeout(timer);
  }, [search]);

  const market = useMarketPages(query);
  const rows = useMemo(
    () => market.data?.pages.flatMap((page) => page.items) ?? [],
    [market.data?.pages],
  );
  const filtered = Boolean(query.category || query.stage || query.search);

  return (
    <section aria-label="Market" className="space-y-4">
      <h2 className="sr-only">Project tokens</h2>
      <EconomyNote />
      <MarketFilters
        query={query}
        search={search}
        onSearchChange={setSearch}
        onQueryChange={setQuery}
      />
      {market.isPending ? (
        <MarketSkeleton />
      ) : market.isError && rows.length === 0 ? (
        <QueryErrorState
          title="The market didn't load"
          error={market.error}
          onRetry={() => void market.refetch()}
        />
      ) : rows.length === 0 ? (
        filtered ? (
          <div className="border-border space-y-3 border-2 p-6">
            <p className="font-semibold">No projects match</p>
            <Button
              type="button"
              variant="outline"
              size="sm"
              onClick={() => {
                setSearch("");
                setQuery({ sort: query.sort });
              }}
            >
              Clear filters
            </Button>
          </div>
        ) : (
          <div className="border-border space-y-3 border-2 p-6">
            <p className="font-semibold">No market data yet</p>
            <p className="text-muted-foreground text-sm">
              No project has a token you can see yet.
            </p>
            <Button asChild variant="outline" size="sm">
              <Link href="/projects">Browse projects</Link>
            </Button>
          </div>
        )
      ) : (
        <>
          {rows.every((row) => row.trading.lastPrice === null) ? (
            <p className="text-muted-foreground text-sm">
              No trades yet, so price, volume and change are unavailable.
            </p>
          ) : null}
          <MarketTable
            rows={rows}
            sort={query.sort}
            onSortChange={(sort) => setQuery({ ...query, sort })}
            busy={market.isPlaceholderData}
          />
          {market.isFetchNextPageError ? (
            <p role="alert" className="text-sm">
              More projects didn&apos;t load.
            </p>
          ) : null}
          {market.hasNextPage ? (
            <Button
              type="button"
              variant="outline"
              disabled={market.isFetchingNextPage}
              aria-busy={market.isFetchingNextPage || undefined}
              onClick={() => void market.fetchNextPage()}
            >
              {market.isFetchingNextPage ? "Loading" : "Show more"}
            </Button>
          ) : null}
        </>
      )}
    </section>
  );
}

function MarketSkeleton() {
  return (
    <div
      role="status"
      aria-label="Loading the market"
      className="motion-safe:animate-pulse"
    >
      {Array.from({ length: 6 }, (_, index) => (
        <div key={index} className="border-border h-20 border-b">
          <div className="bg-secondary mt-4 h-4 w-1/3" />
          <div className="bg-secondary mt-3 h-3 w-1/2" />
        </div>
      ))}
    </div>
  );
}
