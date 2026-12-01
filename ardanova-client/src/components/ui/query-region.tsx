"use client";

import type { ReactNode } from "react";

import { cn } from "~/lib/utils";

import { EmptyState } from "./empty-state";
import { QueryErrorState } from "./query-error-state";

/** The slice of a react-query / tRPC `useQuery` result that `QueryRegion` reads. */
export interface QueryRegionQuery<T> {
  data: T | undefined;
  isLoading: boolean;
  isFetching?: boolean;
  isError?: boolean;
  error: unknown;
  refetch: () => unknown;
}

export interface QueryRegionEmpty {
  title: string;
  description?: string;
  /** Exactly one `Button`; make it "Clear filters" when filters caused the emptiness. */
  action?: ReactNode;
}

function DefaultSkeleton() {
  return (
    <div className="space-y-3" aria-hidden="true">
      {[0, 1, 2].map((row) => (
        <div key={row} className="bg-secondary h-16 animate-pulse" />
      ))}
    </div>
  );
}

function defaultIsEmpty(data: unknown): boolean {
  return Array.isArray(data) && data.length === 0;
}

function capitalize(text: string): string {
  return text.charAt(0).toUpperCase() + text.slice(1);
}

/** Loading, error, empty and content states for one query. See `src/components/ui/AGENTS.md` §page-kit. */
export function QueryRegion<T>({
  query,
  label,
  skeleton,
  empty,
  isEmpty = defaultIsEmpty,
  children,
  className,
}: {
  query: QueryRegionQuery<T>;
  /** Plural noun for announcements and the error title, e.g. "projects". */
  label: string;
  skeleton?: ReactNode;
  empty: QueryRegionEmpty;
  isEmpty?: (data: T) => boolean;
  children: (data: T) => ReactNode;
  className?: string;
}) {
  const data = query.data;

  // A refetch failure keeps stale data on screen; only a failure with nothing to show takes over.
  if ((query.isError ?? Boolean(query.error)) && data === undefined) {
    return (
      <QueryErrorState
        className={className}
        title={`${capitalize(label)} didn't load`}
        error={query.error}
        onRetry={() => void query.refetch()}
      />
    );
  }

  if (query.isLoading || data === undefined) {
    return (
      <div role="status" className={className}>
        <span className="sr-only">Loading {label}</span>
        {skeleton ?? <DefaultSkeleton />}
      </div>
    );
  }

  if (isEmpty(data)) {
    return <EmptyState className={className} {...empty} />;
  }

  return (
    <div className={cn("space-y-3", className)}>
      <p
        aria-live="polite"
        className={cn(
          "text-muted-foreground font-mono text-xs",
          !query.isFetching && "sr-only",
        )}
      >
        {query.isFetching ? "Updating" : ""}
      </p>
      {children(data)}
    </div>
  );
}
