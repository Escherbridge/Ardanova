"use client";

import { useEffect, useState, type ReactNode } from "react";

import { FilterChip } from "~/components/ui/filter-bar";

import { FeedFilterSelect, FeedFilterToolbar } from "./feed-filter-toolbar";

export interface FeedListField {
  id: string;
  label: string;
  value: string;
  /** The value that means "not filtered"; it never shows as a chip. */
  defaultValue: string;
  options: ReadonlyArray<{ id: string; label: string }>;
}

export interface FeedListToolbarProps {
  idPrefix: string;
  searchLabel?: string;
  query?: string;
  onQueryChange?: (value: string) => void;
  fields: readonly FeedListField[];
  onFieldChange: (fieldId: string, value: string) => void;
  /** Resets the search and every field: the one "Clear all" on the page. */
  onClearAll: () => void;
  /** Beside the Filters button, e.g. a Board / List switch. */
  actions?: ReactNode;
}

/** The bar above every list's cards: search, Filters panel of selects, a chip per active field, one "Clear all". */
export function FeedListToolbar({
  idPrefix,
  searchLabel,
  query = "",
  onQueryChange,
  fields,
  onFieldChange,
  onClearAll,
  actions,
}: FeedListToolbarProps) {
  const active = fields.filter((field) => field.value !== field.defaultValue);
  const hasActive = active.length > 0;
  const [expanded, setExpanded] = useState(hasActive);
  // The URL is read after hydration, so a reload on a filtered URL opens the panel when the values arrive.
  useEffect(() => {
    if (hasActive) setExpanded(true);
  }, [hasActive]);
  return (
    <FeedFilterToolbar
      idPrefix={idPrefix}
      searchLabel={searchLabel}
      query={query}
      onQueryChange={onQueryChange}
      searchInputType="search"
      expanded={expanded}
      onExpandedChange={setExpanded}
      activeFilterCount={active.length}
      isFiltered={hasActive || query.trim().length > 0}
      onClearAll={onClearAll}
      actions={actions}
      chips={active.map((field) => (
        <FilterChip
          key={field.id}
          label={
            field.options.find((option) => option.id === field.value)?.label ??
            field.value
          }
          onClear={() => onFieldChange(field.id, field.defaultValue)}
        />
      ))}
    >
      {fields.map((field) => (
        <FeedFilterSelect
          key={field.id}
          id={`${idPrefix}-${field.id}`}
          label={field.label}
          value={field.value}
          onChange={(value) => onFieldChange(field.id, value)}
          options={field.options}
        />
      ))}
    </FeedFilterToolbar>
  );
}
