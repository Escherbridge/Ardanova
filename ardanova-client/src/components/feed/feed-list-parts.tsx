"use client";

import { useState, useEffect, type ReactNode } from "react";
import { Loader2 } from "lucide-react";

import { Button } from "~/components/ui/button";
import { EmptyState } from "~/components/ui/empty-state";
import { QueryErrorState } from "~/components/ui/query-error-state";

import { FeedSkeleton } from "./feed-stream";
import { useInView } from "./use-in-view";

export const LIST_PAGE_SIZE = 20;

/** Client-side paging for a list the API returns whole: shows `pageSize` more each time, back to one page when `resetKey` changes. */
export function useRevealMore<Item>(
  items: readonly Item[],
  resetKey: string,
  pageSize = LIST_PAGE_SIZE,
) {
  const [shown, setShown] = useState({ resetKey, count: pageSize });
  const count = shown.resetKey === resetKey ? shown.count : pageSize;
  return {
    visible: items.slice(0, count),
    hasMore: items.length > count,
    loadedCount: Math.min(count, items.length),
    loadMore: () => setShown({ resetKey, count: count + pageSize }),
  };
}

/**
 * The stream's paging model for a list: a sentinel that loads the next page as it nears the viewport, plus the
 * "Load more" button as the fallback. Ends silently, like a scoped stream.
 */
export function FeedListFooter({
  hasMore,
  loading = false,
  loadedCount,
  onLoadMore,
}: {
  hasMore: boolean;
  loading?: boolean;
  /** Changes whenever a page lands, so a fast answer re-arms the sentinel (see AGENTS.md §FeedStream). */
  loadedCount: number;
  onLoadMore: () => void;
}) {
  const [sentinel, setSentinel] = useState<HTMLDivElement | null>(null);
  const sentinelInView = useInView(sentinel);
  useEffect(() => {
    if (sentinelInView && hasMore && !loading) onLoadMore();
    // onLoadMore is a fresh closure each render; loadedCount is what re-arms the sentinel.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [sentinelInView, hasMore, loading, loadedCount]);
  return (
    <>
      <div ref={setSentinel} aria-hidden className="h-px" />
      {hasMore ? (
        <div className="mt-4 flex justify-center">
          <Button
            type="button"
            variant="ghost"
            size="sm"
            disabled={loading}
            onClick={onLoadMore}
          >
            {loading ? (
              <>
                <Loader2 aria-hidden className="animate-spin" />
                Loading
              </>
            ) : (
              "Load more"
            )}
          </Button>
        </div>
      ) : null}
    </>
  );
}

/**
 * Loading, error and empty for a list of cards, from the stream's own pieces: `FeedSkeleton`, `QueryErrorState`,
 * `EmptyState`. A filtered-empty list names the filters and offers no button: the toolbar's "Clear all" is the only one.
 */
export function FeedListRegion({
  isPending,
  error,
  onRetry,
  errorTitle,
  count,
  filtered,
  empty,
  children,
}: {
  isPending: boolean;
  error?: unknown;
  onRetry?: () => void;
  errorTitle: string;
  /** Cards after filtering. */
  count: number;
  filtered: boolean;
  /** What an unfiltered empty list says, with its one next step. */
  empty: { title: string; description?: string; action?: ReactNode };
  children: ReactNode;
}) {
  if (error) {
    return (
      <QueryErrorState
        title={errorTitle}
        error={error}
        onRetry={onRetry}
        retryLabel="Retry"
      />
    );
  }
  if (isPending) return <FeedSkeleton />;
  if (count === 0) {
    return filtered ? (
      <EmptyState variant="compact" title="Nothing matches these filters" />
    ) : (
      <EmptyState variant="compact" {...empty} />
    );
  }
  return <>{children}</>;
}
