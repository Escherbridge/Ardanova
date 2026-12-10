import type { CSSProperties, HTMLAttributes, ReactNode } from "react";

import { cn } from "~/lib/utils";

export interface FeedItemCardProps {
  /** Avatar (or any lead mark), left of the byline. */
  leading?: ReactNode;
  /** Author, kind label, time, subject: one wrapping line. */
  byline?: ReactNode;
  /** State badge; wraps under the byline so a narrow screen never clips it. */
  badges?: ReactNode;
  /** The object's body: heading, facts, media. */
  children?: ReactNode;
  chips?: ReactNode;
  /** The one primary action (and its siblings), full width on mobile. */
  action: ReactNode;
  /** Footer, left: counters and the like toggle. */
  counters?: ReactNode;
  /** Context line above the body ("Following Barn raising"). */
  reason?: ReactNode;
  /** Red left rule for a raised card. */
  ruled?: boolean;
  /** Under the footer, e.g. the open inline reply. */
  reply?: ReactNode;
  /** ARIA feed position, labels and test hooks. */
  articleProps?: HTMLAttributes<HTMLElement> &
    Record<`data-${string}`, string | undefined>;
  /** `compact` is for boards and rails: tighter padding, a smaller avatar and title, no body indent. */
  density?: FeedCardDensity;
  style?: CSSProperties;
  className?: string;
}

export type FeedCardDensity = "comfortable" | "compact";

/**
 * The one card shell every feed surface shares (Home, tag, project stream, Governance, Guilds, Events,
 * Opportunities, Projects): byline row, state badge, body, chips, footer action. Layout only;
 * `FeedCard` supplies the data. See `AGENTS.md` §One card, one toolbar.
 */
export function FeedItemCard({
  leading,
  byline,
  badges,
  children,
  chips,
  action,
  counters,
  reason,
  ruled,
  reply,
  articleProps,
  density = "comfortable",
  style,
  className,
}: FeedItemCardProps) {
  const compact = density === "compact";
  return (
    <article
      {...articleProps}
      data-feed-item-card=""
      data-density={density}
      style={style}
      className={cn(
        "group/card border-border bg-card hover:bg-card/80 min-w-0 border-b-2 break-words transition-colors",
        ruled && "border-l-primary border-l-[3px]",
        className,
      )}
    >
      <div className={compact ? "p-3" : "p-4"}>
        <div className="flex items-start gap-3">
          {leading}
          <div className="min-w-0 flex-1">
            <div className="flex flex-wrap items-center gap-x-2">{byline}</div>
            {badges ? (
              <div className="flex flex-wrap items-center gap-2">{badges}</div>
            ) : null}
          </div>
        </div>

        <div className={cn("mt-2", !compact && "sm:pl-14")}>
          {reason ? (
            <p className="text-muted-foreground mb-1 flex items-center gap-1.5 font-mono text-xs">
              {reason}
            </p>
          ) : null}
          {children}
          {chips ? (
            <div className="mt-3 flex flex-wrap gap-2">{chips}</div>
          ) : null}
          <footer
            className={cn(
              "flex flex-col gap-2 sm:flex-row sm:items-center [&_a]:min-h-11 [&_button]:min-h-11",
              compact ? "mt-2" : "mt-4",
              counters ? "sm:justify-between" : "sm:justify-end",
            )}
          >
            {counters ? (
              <div className="text-muted-foreground flex items-center gap-3 font-mono text-xs">
                {counters}
              </div>
            ) : null}
            <div className="flex flex-col gap-2 sm:flex-row sm:items-center">
              {action}
            </div>
          </footer>
          {reply}
        </div>
      </div>
    </article>
  );
}
