"use client";

import { useId } from "react";

import { FilterBar, FilterChip } from "~/components/ui/filter-bar";
import {
  MARKET_SORTS,
  type MarketQuery,
  type MarketSort,
} from "~/lib/contracts/market-contract";
import { PROJECT_STATUSES } from "~/lib/contracts/project-contract";
import {
  SECTOR_LABELS,
  categoryLabel,
  humanizeCode,
} from "~/lib/taxonomy/labels";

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

  return (
    <form
      role="search"
      aria-label="Filter the market"
      onSubmit={(event) => event.preventDefault()}
      className="space-y-2"
    >
      <FilterBar>
        <div className="min-w-48 flex-1">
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
            onQueryChange({
              ...query,
              category: event.target.value || undefined,
            })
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
          className={control}
        >
          {MARKET_SORTS.map((sort) => (
            <option key={sort} value={sort}>
              {SORT_LABELS[sort]}
            </option>
          ))}
        </select>
      </FilterBar>
      {query.category || query.stage ? (
        <div className="flex flex-wrap gap-2">
          {query.category ? (
            <FilterChip
              label={categoryLabel(query.category)}
              onClear={() => onQueryChange({ ...query, category: undefined })}
            />
          ) : null}
          {query.stage ? (
            <FilterChip
              label={humanizeCode(query.stage)}
              onClear={() => onQueryChange({ ...query, stage: undefined })}
            />
          ) : null}
        </div>
      ) : null}
    </form>
  );
}
