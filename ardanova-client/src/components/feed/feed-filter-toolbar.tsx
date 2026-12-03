import type { ReactNode } from "react";
import { Search, SlidersHorizontal, X } from "lucide-react";

import { Badge } from "~/components/ui/badge";
import { Button } from "~/components/ui/button";
import { FilterBar } from "~/components/ui/filter-bar";

export interface FeedFilterToolbarProps {
  /** `governance` gives panel id `governance-filters` and search id `governance-search`. */
  idPrefix: string;
  /** Accessible name and placeholder base, e.g. "Search proposals". Omit with `onQueryChange` where the API has no search (the stream). */
  searchLabel?: string;
  query?: string;
  onQueryChange?: (value: string) => void;
  /** `search` gives the input the searchbox role and the native clear. */
  searchInputType?: "text" | "search";
  expanded: boolean;
  onExpandedChange: (expanded: boolean) => void;
  activeFilterCount: number;
  /** Shows "Clear all" when anything is filtered. */
  isFiltered: boolean;
  onClearAll: () => void;
  /** One FilterChip per active filter. */
  chips?: ReactNode;
  /** Beside the Filters button (a Board / List switch). */
  actions?: ReactNode;
  /** The FeedFilterSelect fields, shown while expanded. */
  children: ReactNode;
}

/** Search + Filters toggle + active chips + expandable field grid; every feed page uses this one bar. */
export function FeedFilterToolbar({
  idPrefix,
  searchLabel = "Search",
  query = "",
  onQueryChange,
  searchInputType = "text",
  expanded,
  onExpandedChange,
  activeFilterCount,
  isFiltered,
  onClearAll,
  chips,
  actions,
  children,
}: FeedFilterToolbarProps) {
  const panelId = `${idPrefix}-filters`;
  const searchId = `${idPrefix}-search`;
  return (
    <>
      <FilterBar
        trailing={
          isFiltered ? (
            <Button
              variant="ghost"
              size="sm"
              onClick={onClearAll}
              className="text-muted-foreground min-h-11"
            >
              Clear all
            </Button>
          ) : undefined
        }
      >
        {onQueryChange ? (
          <FeedSearchBox
            id={searchId}
            label={searchLabel}
            type={searchInputType}
            query={query}
            onQueryChange={onQueryChange}
          />
        ) : null}
        <Button
          variant={expanded ? "neon" : "outline"}
          size="sm"
          onClick={() => onExpandedChange(!expanded)}
          aria-expanded={expanded}
          aria-controls={panelId}
          className="min-h-11 gap-1.5"
        >
          <SlidersHorizontal aria-hidden="true" className="size-4" />
          Filters
          {activeFilterCount > 0 && !expanded ? (
            <Badge variant="neon" size="sm" className="ml-1">
              {activeFilterCount}
            </Badge>
          ) : null}
        </Button>
        {actions}
        {chips}
      </FilterBar>

      {expanded ? (
        <div
          id={panelId}
          className="border-border grid grid-cols-1 gap-3 border-2 p-4 sm:grid-cols-2 lg:grid-cols-3"
        >
          {children}
        </div>
      ) : null}
    </>
  );
}

function FeedSearchBox({
  id,
  label,
  type,
  query,
  onQueryChange,
}: {
  id: string;
  label: string;
  type: "text" | "search";
  query: string;
  onQueryChange: (value: string) => void;
}) {
  return (
    <div className="relative min-w-0 flex-1 basis-64">
      <label htmlFor={id} className="sr-only">
        {label}
      </label>
      <Search
        aria-hidden="true"
        className="text-muted-foreground absolute top-1/2 left-3 size-4 -translate-y-1/2"
      />
      <input
        type={type}
        id={id}
        value={query}
        onChange={(event) => onQueryChange(event.target.value)}
        placeholder={`${label}...`}
        className="bg-card border-border text-foreground placeholder:text-muted-foreground focus-visible:outline-ring min-h-11 w-full border-2 py-2 pr-11 pl-10 text-sm focus-visible:outline-2"
      />
      {query ? (
        <button
          type="button"
          onClick={() => onQueryChange("")}
          aria-label="Clear search"
          className="text-muted-foreground hover:text-foreground focus-visible:outline-ring absolute top-1/2 right-0 flex min-h-11 min-w-11 -translate-y-1/2 items-center justify-center focus-visible:outline-2"
        >
          <X aria-hidden="true" className="size-4" />
        </button>
      ) : null}
    </div>
  );
}

/** One labelled native select (the OS picker on a phone, 44px tall). */
export function FeedFilterSelect({
  id,
  label,
  value,
  onChange,
  options,
}: {
  id: string;
  label: string;
  value: string;
  onChange: (value: string) => void;
  options: ReadonlyArray<{ id: string; label: string }>;
}) {
  return (
    <div>
      <label
        htmlFor={id}
        className="text-muted-foreground mb-1.5 block text-xs"
      >
        {label}
      </label>
      <select
        id={id}
        value={value}
        onChange={(event) => onChange(event.target.value)}
        className="bg-card border-border text-foreground focus-visible:outline-ring min-h-11 w-full cursor-pointer border-2 px-3 py-2 text-sm focus-visible:outline-2"
      >
        {options.map((option) => (
          <option key={option.id} value={option.id}>
            {option.label}
          </option>
        ))}
      </select>
    </div>
  );
}
