"use client";

import {
  useCallback,
  useEffect,
  useMemo,
  useState,
  useSyncExternalStore,
} from "react";

import {
  FEED_SUBJECT_KINDS,
  FEED_VIEWS,
  type FeedSubjectKind,
  type FeedView,
} from "~/lib/contracts/feed-contract";
import { Button } from "~/components/ui/button";
import { EmptyState } from "~/components/ui/empty-state";
import { FilterChip } from "~/components/ui/filter-bar";
import { cn } from "~/lib/utils";

import { FEED_KIND_LABELS } from "./composer/composer-kinds";
import { FeedFilterToolbar } from "./feed-filter-toolbar";

export const FEED_VIEW_LABELS: Record<FeedView, string> = {
  all: "All",
  "needs-you": "Needs you",
  following: "Following",
  mine: "Mine",
};

const listeners = new Set<() => void>();
const notifyUrlChange = () => listeners.forEach((listener) => listener());

function subscribeToUrl(listener: () => void) {
  listeners.add(listener);
  window.addEventListener("popstate", listener);
  return () => {
    listeners.delete(listener);
    window.removeEventListener("popstate", listener);
  };
}

function viewIn(params: URLSearchParams): FeedView {
  const view = params.get("view");
  return FEED_VIEWS.find((known) => known === view) ?? "all";
}

function kindsIn(params: URLSearchParams): FeedSubjectKind[] {
  const named = (params.get("kinds") ?? "").split(",");
  return FEED_SUBJECT_KINDS.filter((kind) => named.includes(kind));
}

/** The URL with `view` and `kinds` set (defaults left out), everything else (e.g. `?mode=`) kept. */
function urlWith(view: FeedView, kinds: readonly FeedSubjectKind[]): URL {
  const url = new URL(window.location.href);
  if (view === "all") url.searchParams.delete("view");
  else url.searchParams.set("view", view);
  if (kinds.length === 0) url.searchParams.delete("kinds");
  else url.searchParams.set("kinds", kinds.join(","));
  return url;
}

/**
 * Home's feed cut, kept in the URL (`?view=`, `?kinds=`) so it survives reload and the back button and can be shared.
 * Every change is a new place to go back to and, in the stream, a new cursor.
 */
export function useFeedFilters() {
  const search = useSyncExternalStore(
    subscribeToUrl,
    () => window.location.search,
    () => "",
  );
  const view = useMemo(() => viewIn(new URLSearchParams(search)), [search]);
  const kinds = useMemo(() => kindsIn(new URLSearchParams(search)), [search]);

  const go = useCallback(
    (nextView: FeedView, nextKinds: readonly FeedSubjectKind[]) => {
      window.history.pushState(null, "", urlWith(nextView, nextKinds));
      notifyUrlChange();
    },
    [],
  );
  // Changing view starts over: a kind filter from another view would silently narrow this one.
  const selectView = useCallback((next: FeedView) => go(next, []), [go]);
  const toggleKind = useCallback(
    (kind: FeedSubjectKind) =>
      go(
        viewIn(new URLSearchParams(window.location.search)),
        kinds.includes(kind)
          ? kinds.filter((known) => known !== kind)
          : FEED_SUBJECT_KINDS.filter(
              (known) => known === kind || kinds.includes(known),
            ),
      ),
    [go, kinds],
  );
  const clearKinds = useCallback(
    () => go(viewIn(new URLSearchParams(window.location.search)), []),
    [go],
  );

  return { view, kinds, selectView, toggleKind, clearKinds };
}

const chipClass =
  "focus-visible:outline-ring inline-flex min-h-11 items-center border px-3 text-sm font-medium transition-colors focus-visible:outline-2 focus-visible:outline-offset-2";

/** The kind filter every stream shares (Home, tag, project): the shared toolbar with its kinds in the panel. */
export function FeedKindFilter({
  kinds,
  onToggleKind,
  onClearKinds,
}: {
  kinds: readonly FeedSubjectKind[];
  onToggleKind: (kind: FeedSubjectKind) => void;
  onClearKinds: () => void;
}) {
  const [expanded, setExpanded] = useState(kinds.length > 0);
  const hasKinds = kinds.length > 0;
  // The URL is read after hydration, so a reload on ?kinds= opens the panel when the kinds arrive.
  useEffect(() => {
    if (hasKinds) setExpanded(true);
  }, [hasKinds]);
  return (
    <FeedFilterToolbar
      idPrefix="feed"
      expanded={expanded}
      onExpandedChange={setExpanded}
      activeFilterCount={kinds.length}
      isFiltered={kinds.length > 0}
      onClearAll={onClearKinds}
      chips={kinds.map((kind) => (
        <FilterChip
          key={kind}
          label={FEED_KIND_LABELS[kind].plural}
          onClear={() => onToggleKind(kind)}
        />
      ))}
    >
      <div
        role="group"
        aria-label="Filter by kind"
        className="col-span-full flex flex-wrap gap-2"
      >
        {FEED_SUBJECT_KINDS.map((kind) => {
          const active = kinds.includes(kind);
          return (
            <button
              key={kind}
              type="button"
              aria-pressed={active}
              onClick={() => onToggleKind(kind)}
              className={cn(
                chipClass,
                active
                  ? "border-foreground bg-foreground text-background"
                  : "border-border bg-card hover:border-foreground",
              )}
            >
              {FEED_KIND_LABELS[kind].plural}
            </button>
          );
        })}
      </div>
    </FeedFilterToolbar>
  );
}

/** What a stream says when a kind filter emptied it; one wording on every stream. */
export function FeedKindEmpty({
  kinds,
  onClearKinds,
}: {
  kinds: readonly FeedSubjectKind[];
  onClearKinds: () => void;
}) {
  const [only] = kinds;
  return (
    <EmptyState
      variant="compact"
      title={
        kinds.length === 1 && only
          ? `No ${FEED_KIND_LABELS[only].plural.toLowerCase()} here`
          : "Nothing matches these filters"
      }
      action={
        <Button type="button" variant="outline" onClick={onClearKinds}>
          Clear filter
        </Button>
      }
    />
  );
}

/** The kind filter above the view tabs (a nav whose current page is `aria-current`). */
export function FeedViews({
  view,
  kinds,
  onSelectView,
  onToggleKind,
  onClearKinds,
}: {
  view: FeedView;
  kinds: readonly FeedSubjectKind[];
  onSelectView: (view: FeedView) => void;
  onToggleKind: (kind: FeedSubjectKind) => void;
  onClearKinds: () => void;
}) {
  return (
    <div className="space-y-3">
      <FeedKindFilter
        kinds={kinds}
        onToggleKind={onToggleKind}
        onClearKinds={onClearKinds}
      />

      <nav aria-label="Feed views">
        <ul className="border-border flex flex-wrap gap-x-5 gap-y-1 border-b">
          {FEED_VIEWS.map((option) => {
            const current = option === view;
            return (
              <li key={option}>
                <a
                  href={option === "all" ? "?" : `?view=${option}`}
                  aria-current={current ? "page" : undefined}
                  onClick={(event) => {
                    event.preventDefault();
                    onSelectView(option);
                  }}
                  className={cn(
                    "focus-visible:outline-ring -mb-px inline-flex min-h-11 items-center border-b-2 text-sm font-semibold focus-visible:outline-2 focus-visible:outline-offset-2",
                    current
                      ? "border-foreground text-foreground"
                      : "text-muted-foreground hover:text-foreground border-transparent",
                  )}
                >
                  {FEED_VIEW_LABELS[option]}
                </a>
              </li>
            );
          })}
        </ul>
      </nav>
    </div>
  );
}
