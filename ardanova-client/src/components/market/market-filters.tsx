"use client";

import { useId } from "react";

import { Button } from "~/components/ui/button";
import {
  MARKET_SORTS,
  type MarketQuery,
  type MarketSort,
} from "~/lib/contracts/market-contract";
import { PROJECT_STATUSES } from "~/lib/contracts/project-contract";
import { SECTOR_LABELS, humanizeCode } from "~/lib/taxonomy/labels";

const SORT_LABELS: Readonly<Record<MarketSort, string>> = {
  activity: "Recent activity",
  funding: "Funding progress",
  holders: "Holders",
  newest: "Newest",
};

const control =
  "border-border bg-background text-foreground min-h-11 min-w-0 border px-3 text-sm";

/** Search, category, stage and sort as labelled controls; sort is also the way to order the stacked phone rows. */
export function MarketFilters({
  query,
  search,
  onSearchChange,
  onQueryChange,
}: {
  query: MarketQuery;
  /** The text in the box, which may run ahead of `query.search` while it is debounced. */
  search: string;
  onSearchChange: (search: string) => void;
  onQueryChange: (query: MarketQuery) => void;
}) {
  const searchId = useId();
  const hasFilters = Boolean(query.category || query.stage || search);

  return (
    <form
      role="search"
      aria-label="Filter the market"
      onSubmit={(event) => event.preventDefault()}
      className="grid grid-cols-2 gap-2 md:grid-cols-[minmax(0,1fr)_auto_auto_auto]"
    >
      <div className="col-span-2 md:col-span-1">
        <label htmlFor={searchId} className="sr-only">
          Search projects or symbols
        </label>
        <input
          id={searchId}
          type="search"
          value={search}
          maxLength={100}
          placeholder="Search projects or symbols"
          onChange={(event) => onSearchChange(event.target.value)}
          className={`${control} w-full`}
        />
      </div>
      <select
        aria-label="Category"
        value={query.category ?? ""}
        onChange={(event) =>
          onQueryChange({ ...query, category: event.target.value || undefined })
        }
        className={control}
      >
        <option value="">All categories</option>
        {Object.entries(SECTOR_LABELS).map(([code, label]) => (
          <option key={code} value={code}>
            {label}
          </option>
        ))}
      </select>
      <select
        aria-label="Stage"
        value={query.stage ?? ""}
        onChange={(event) =>
          onQueryChange({ ...query, stage: event.target.value || undefined })
        }
        className={control}
      >
        <option value="">All stages</option>
        {PROJECT_STATUSES.map((stage) => (
          <option key={stage} value={stage}>
            {humanizeCode(stage)}
          </option>
        ))}
      </select>
      <select
        aria-label="Sort by"
        value={query.sort}
        onChange={(event) =>
          onQueryChange({ ...query, sort: event.target.value as MarketSort })
        }
        className={`${control} col-span-2 md:col-span-1`}
      >
        {MARKET_SORTS.map((sort) => (
          <option key={sort} value={sort}>
            {SORT_LABELS[sort]}
          </option>
        ))}
      </select>
      {hasFilters ? (
        <div className="col-span-2 md:col-span-4">
          <Button
            type="button"
            variant="ghost"
            size="sm"
            onClick={() => {
              onSearchChange("");
              onQueryChange({ sort: query.sort });
            }}
          >
            Clear filters
          </Button>
        </div>
      ) : null}
    </form>
  );
}
