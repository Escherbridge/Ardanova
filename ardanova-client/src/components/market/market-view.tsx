"use client";

import { useEffect, useMemo, useState } from "react";
import Link from "next/link";

import { FeedListToolbar } from "~/components/feed/feed-list-toolbar";
import {
  FeedListFooter,
  FeedListRegion,
} from "~/components/feed/feed-list-parts";
import { useUrlFilters } from "~/components/feed/use-url-filters";
import { Button } from "~/components/ui/button";
import { QueryErrorState } from "~/components/ui/query-error-state";
import { useMarketPages } from "~/components/market/use-market-pages";
import {
  MARKET_SORTS,
  type MarketQuery,
  type MarketSort,
} from "~/lib/contracts/market-contract";
import { PROJECT_STATUSES } from "~/lib/contracts/project-contract";
import { SECTOR_LABELS, humanizeCode } from "~/lib/taxonomy/labels";

import { EconomyNote } from "./economy-note";
import { MarketCard } from "./market-card";

const SEARCH_DEBOUNCE_MS = 300;

/** Market filters live in the URL under their own keys, so Home's feed filters (`?kinds=`, `?view=`) are left alone. */
const MARKET_FILTER_DEFAULTS = {
  mq: "",
  mcategory: "all",
  mstage: "all",
  msort: "activity",
} as const;

const SORT_LABELS: Readonly<Record<MarketSort, string>> = {
  activity: "Recent activity",
  funding: "Funding progress",
  holders: "Holders",
  newest: "Newest",
};

const CATEGORY_OPTIONS = [
  { id: "all", label: "All categories" },
  ...Object.entries(SECTOR_LABELS).map(([id, label]) => ({ id, label })),
];
const STAGE_OPTIONS = [
  { id: "all", label: "All stages" },
  ...PROJECT_STATUSES.map((id) => ({ id, label: humanizeCode(id) })),
];
const SORT_OPTIONS = MARKET_SORTS.map((id) => ({
  id,
  label: SORT_LABELS[id],
}));

const isMarketSort = (value: string): value is MarketSort =>
  MARKET_SORTS.some((sort) => sort === value);

/** The token market: economy label, the shared toolbar, project cards and the stream's paging. See ./AGENTS.md. */
export function MarketView() {
  const { values, set, reset } = useUrlFilters(MARKET_FILTER_DEFAULTS);
  const search = values.mq;
  const sort = isMarketSort(values.msort) ? values.msort : "activity";

  // Free text reaches the API after a pause, not on every keystroke.
  const [debouncedSearch, setDebouncedSearch] = useState(search);
  useEffect(() => {
    const timer = setTimeout(
      () => setDebouncedSearch(search),
      SEARCH_DEBOUNCE_MS,
    );
    return () => clearTimeout(timer);
  }, [search]);

  const query: MarketQuery = {
    sort,
    category: values.mcategory === "all" ? undefined : values.mcategory,
    stage: values.mstage === "all" ? undefined : values.mstage,
    search: debouncedSearch,
  };
  const market = useMarketPages(query);
  const rows = useMemo(
    () => market.data?.pages.flatMap((page) => page.items) ?? [],
    [market.data?.pages],
  );
  const filtered = Boolean(query.category || query.stage || query.search);

  return (
    <section aria-label="Market" className="space-y-4">
      <h2 className="sr-only">Project units</h2>
      <EconomyNote />
      <FeedListToolbar
        idPrefix="market"
        searchLabel="Search projects or symbols"
        query={search}
        onQueryChange={(value) => set({ mq: value }, { replace: true })}
        fields={[
          {
            id: "mcategory",
            label: "Category",
            value: values.mcategory,
            defaultValue: MARKET_FILTER_DEFAULTS.mcategory,
            options: CATEGORY_OPTIONS,
          },
          {
            id: "mstage",
            label: "Stage",
            value: values.mstage,
            defaultValue: MARKET_FILTER_DEFAULTS.mstage,
            options: STAGE_OPTIONS,
          },
          {
            id: "msort",
            label: "Sort by",
            value: sort,
            defaultValue: MARKET_FILTER_DEFAULTS.msort,
            options: SORT_OPTIONS,
          },
        ]}
        onFieldChange={(id, value) => set({ [id]: value })}
        onClearAll={() => reset()}
      />
      <FeedListRegion
        isPending={market.isPending}
        error={market.isError && rows.length === 0 ? market.error : undefined}
        onRetry={() => void market.refetch()}
        errorTitle="The market didn't load"
        count={rows.length}
        filtered={filtered}
        empty={{
          title: "No market data yet",
          description: "No project has units you can see yet.",
          action: (
            <Button asChild variant="outline" size="sm">
              <Link href="/projects">Browse projects</Link>
            </Button>
          ),
        }}
      >
        {rows.every((row) => row.trading.lastPrice === null) ? (
          <p className="text-muted-foreground mb-3 text-sm">
            No trades yet, so price, volume and change are unavailable.
          </p>
        ) : null}
        <div
          aria-busy={market.isPlaceholderData || undefined}
          className="flex flex-col"
        >
          {rows.map((row) => (
            <MarketCard key={row.project.id} row={row} />
          ))}
        </div>
        {market.isFetchNextPageError ? (
          <QueryErrorState
            className="mt-4"
            title="More projects didn't load."
            error={market.error}
            onRetry={() => void market.fetchNextPage()}
            retryLabel="Retry"
          />
        ) : (
          <FeedListFooter
            hasMore={Boolean(market.hasNextPage)}
            loading={market.isFetchingNextPage}
            loadedCount={rows.length}
            onLoadMore={() => void market.fetchNextPage()}
          />
        )}
      </FeedListRegion>
    </section>
  );
}
