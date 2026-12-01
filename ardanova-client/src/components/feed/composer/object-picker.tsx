"use client";

import { useId, useRef, useState, type KeyboardEvent } from "react";
import Link from "next/link";
import { Loader2 } from "lucide-react";

import { cn } from "~/lib/utils";

import { SHARE_KINDS, shareKindSpec, type ShareKind } from "./composer-kinds";
import type { ShareCandidate } from "./use-share-candidates";

/**
 * A searchable list of the member's own things, each row showing its kind and title. One option is chosen at a time
 * (arrow keys move through the rows, Enter or Space chooses), and every kind offered also links to its create page.
 */
export function ObjectPicker({
  label,
  kinds,
  candidates,
  isLoading,
  hasFailure,
  value,
  onChange,
}: {
  /** Accessible name of the list, e.g. "Your items". */
  label: string;
  kinds: readonly ShareKind[];
  candidates: readonly ShareCandidate[];
  isLoading: boolean;
  hasFailure: boolean;
  /** `ShareCandidate.key` of the chosen row, or null. */
  value: string | null;
  onChange: (candidate: ShareCandidate | null) => void;
}) {
  const searchId = useId();
  const listRef = useRef<HTMLDivElement>(null);
  const [search, setSearch] = useState("");

  const needle = search.trim().toLowerCase();
  const rows = candidates.filter((row) =>
    needle
      ? `${shareKindSpec(row.kind).label} ${row.title}`
          .toLowerCase()
          .includes(needle)
      : true,
  );
  const creatable = SHARE_KINDS.filter(
    (spec) => kinds.includes(spec.kind) && spec.createHref,
  );

  const moveBetweenRows = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key !== "ArrowDown" && event.key !== "ArrowUp") return;
    const options = Array.from(
      listRef.current?.querySelectorAll<HTMLButtonElement>('[role="option"]') ??
        [],
    );
    const current = options.findIndex(
      (option) => option === document.activeElement,
    );
    if (current < 0) return;
    event.preventDefault();
    const next = options[current + (event.key === "ArrowDown" ? 1 : -1)];
    next?.focus();
  };

  return (
    <div className="space-y-2 px-4 py-3">
      <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
        <label
          htmlFor={searchId}
          className="text-muted-foreground shrink-0 font-mono text-xs font-semibold tracking-[0.08em] uppercase"
        >
          Search
        </label>
        <input
          id={searchId}
          type="search"
          value={search}
          onChange={(event) => setSearch(event.target.value)}
          className="border-border bg-background hover:border-foreground focus-visible:outline-ring min-h-11 min-w-0 flex-1 border px-2.5 text-sm transition-colors focus-visible:outline-2 focus-visible:outline-offset-1"
        />
      </div>

      <div
        ref={listRef}
        role="listbox"
        aria-label={label}
        onKeyDown={moveBetweenRows}
        className="border-border max-h-56 overflow-y-auto border"
      >
        {rows.map((row, index) => {
          const selected = row.key === value;
          return (
            <button
              key={row.key}
              type="button"
              role="option"
              aria-selected={selected}
              // Roving: the chosen row, else the first row, is the tab stop.
              tabIndex={selected || (value === null && index === 0) ? 0 : -1}
              onClick={() => onChange(selected ? null : row)}
              className={cn(
                "border-border focus-visible:outline-ring flex min-h-11 w-full items-baseline gap-3 border-b px-3 py-2 text-left text-sm last:border-b-0 focus-visible:outline-2 focus-visible:-outline-offset-2",
                selected
                  ? "bg-foreground text-background"
                  : "hover:bg-secondary",
              )}
            >
              <span
                className={cn(
                  "w-24 shrink-0 font-mono text-xs tracking-[0.06em] uppercase",
                  selected ? "opacity-80" : "text-muted-foreground",
                )}
              >
                {shareKindSpec(row.kind).label}
              </span>
              <span className="min-w-0 truncate font-medium">{row.title}</span>
            </button>
          );
        })}
        {rows.length === 0 ? (
          <p
            role={isLoading ? "status" : undefined}
            className="text-muted-foreground flex items-center gap-2 px-3 py-3 text-sm"
          >
            {isLoading ? (
              <>
                <Loader2 aria-hidden className="size-4 animate-spin" />
                Loading
              </>
            ) : hasFailure ? (
              "Your list didn't load. Try again in a moment."
            ) : needle ? (
              "Nothing matches."
            ) : (
              "Nothing here yet."
            )}
          </p>
        ) : null}
      </div>

      {creatable.length > 0 ? (
        <nav
          aria-label="Create new"
          className="flex flex-wrap items-center gap-x-4 gap-y-1"
        >
          <span
            aria-hidden
            className="text-muted-foreground font-mono text-xs font-semibold tracking-[0.08em] uppercase"
          >
            Create new…
          </span>
          {creatable.map((spec) => (
            <Link
              key={spec.kind}
              href={spec.createHref!}
              className="focus-visible:outline-ring inline-flex min-h-8 items-center text-sm font-semibold underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2"
            >
              {spec.label}
            </Link>
          ))}
        </nav>
      ) : null}
    </div>
  );
}
