import type { ReactNode } from "react";

import { cn } from "~/lib/utils";

/** Page title block: the page's only `h1`, an actions slot, and a closing rule. See `src/components/ui/AGENTS.md` §page-kit. */
export function PageHeader({
  title,
  kicker,
  description,
  crumbs,
  actions,
  className,
}: {
  title: string;
  kicker?: string;
  description?: string;
  crumbs?: ReactNode;
  /** At most one primary `Button` per page. */
  actions?: ReactNode;
  className?: string;
}) {
  return (
    <header className={cn("space-y-3", className)}>
      {crumbs ? (
        <div className="text-muted-foreground text-sm">{crumbs}</div>
      ) : null}
      <div className="flex flex-col gap-3 sm:flex-row sm:items-end sm:justify-between">
        <div className="min-w-0 space-y-1">
          {kicker ? (
            <p className="label text-muted-foreground font-mono text-xs tracking-[0.08em] uppercase">
              {kicker}
            </p>
          ) : null}
          <h1 className="page-title text-2xl font-extrabold tracking-[-0.02em] lg:text-3xl">
            {title}
          </h1>
          {description ? (
            <p className="text-muted-foreground max-w-prose text-sm leading-6">
              {description}
            </p>
          ) : null}
        </div>
        {actions ? (
          <div className="flex shrink-0 flex-wrap items-center gap-2">
            {actions}
          </div>
        ) : null}
      </div>
      <hr className="border-foreground border-t-2" />
    </header>
  );
}
