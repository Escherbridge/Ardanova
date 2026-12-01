"use client";

import { useEffect, useMemo, useState } from "react";
import Link from "next/link";

import { Button } from "~/components/ui/button";
import { QueryRegion } from "~/components/ui/query-region";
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
    () => market.data?.pages.flatMap((page) => page.items),
    [market.data?.pages],
  );
  const filtered = Boolean(query.category || query.stage || query.search);
  const clearFilters = () => {
    setSearch("");
    setQuery({ sort: query.sort });
  };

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
      <QueryRegion
        label="the market"
        query={{
          data: rows,
          isLoading: market.isPending,
          isFetching: market.isFetching,
          isError: market.isError,
          error: market.error,
          refetch: market.refetch,
        }}
        isEmpty={(items) => items.length === 0}
        empty={
          filtered
            ? {
                title: "No projects match",
                action: (
                  <Button
                    type="button"
                    variant="outline"
                    size="sm"
                    onClick={clearFilters}
                  >
                    Clear filters
                  </Button>
                ),
              }
            : {
                title: "No market data yet",
                description: "No project has a token you can see yet.",
                action: (
                  <Button asChild variant="outline" size="sm">
                    <Link href="/projects">Browse projects</Link>
                  </Button>
                ),
              }
        }
      >
        {(items) => (
          <>
            {items.every((row) => row.trading.lastPrice === null) ? (
              <p className="text-muted-foreground text-sm">
                No trades yet, so price, volume and change are unavailable.
              </p>
            ) : null}
            <MarketTable
              rows={items}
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
      </QueryRegion>
    </section>
  );
}
