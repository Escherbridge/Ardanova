import {
  useId,
  type CSSProperties,
  type HTMLAttributes,
  type ReactNode,
} from "react";
import Link from "next/link";

import { Avatar, AvatarFallback, AvatarImage } from "~/components/ui/avatar";
import { cn } from "~/lib/utils";

export interface FeedItemCardAuthor {
  name: string;
  /** Profile link wrapped around the avatar and the name. */
  href?: string;
  image?: string | null;
  /** Shown when there is no image; defaults to the name's first letter. */
  fallback?: ReactNode;
}

export interface FeedItemCardProps {
  /** Omit when the title already names the subject (a guild); then pass `leading`. */
  author?: FeedItemCardAuthor;
  /** Replaces the avatar, e.g. an event's date tile. */
  leading?: ReactNode;
  /** After the author name on the same line: project, time. */
  byline?: ReactNode;
  /** State and type badges; they wrap under the byline so a narrow screen never clips them. */
  badges?: ReactNode;
  /** Omit with `href` when the body carries its own heading (stream cards). */
  title?: string;
  /** Where the title goes. */
  href?: string;
  summary?: ReactNode;
  /** Extra per-object body between the summary and the chips (e.g. vote bars). */
  children?: ReactNode;
  chips?: ReactNode;
  /** Icon + text facts: compensation, place, deadline, counts. */
  meta?: ReactNode;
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
  /** ARIA feed position and test hooks; `aria-labelledby` here replaces the title label. */
  articleProps?: HTMLAttributes<HTMLElement> &
    Record<`data-${string}`, string | undefined>;
  style?: CSSProperties;
  className?: string;
}

/** Byline link with a 44px target; use for project and organizer links. */
export function FeedMetaLink({
  href,
  children,
}: {
  href: string;
  children: ReactNode;
}) {
  return (
    <Link
      href={href}
      className="text-muted-foreground hover:text-primary focus-visible:outline-ring inline-flex min-h-11 items-center text-sm break-words transition-colors focus-visible:outline-2"
    >
      {children}
    </Link>
  );
}

/** Dot between byline parts. */
export function FeedBylineDot() {
  return (
    <span aria-hidden="true" className="text-muted-foreground text-sm">
      ·
    </span>
  );
}

/**
 * The one card every feed surface shares (Home, tag, project stream, Governance, Guilds, Events, Opportunities,
 * Projects): author row, badges, title, body, chips, facts, footer action. Layout only; callers pass the data.
 * See `AGENTS.md` §Feed item card.
 */
export function FeedItemCard({
  author,
  leading,
  byline,
  badges,
  title,
  href,
  summary,
  children,
  chips,
  meta,
  action,
  counters,
  reason,
  ruled,
  reply,
  articleProps,
  style,
  className,
}: FeedItemCardProps) {
  const titleId = useId();

  const avatar = author ? (
    <Avatar className="border-border size-11 border-2">
      {author.image ? <AvatarImage src={author.image} alt="" /> : null}
      <AvatarFallback>
        {author.fallback ?? author.name.charAt(0)}
      </AvatarFallback>
    </Avatar>
  ) : null;

  return (
    <article
      aria-labelledby={title ? titleId : undefined}
      {...articleProps}
      data-feed-item-card=""
      style={style}
      className={cn(
        "border-border bg-card hover:bg-card/80 min-w-0 border-b-2 break-words transition-colors",
        ruled && "border-l-primary border-l-[3px]",
        className,
      )}
    >
      <div className="p-4">
        <div className="flex items-start gap-3">
          {leading ??
            (!author ? null : author.href ? (
              <Link
                href={author.href}
                aria-label={`View ${author.name}'s profile`}
                className="focus-visible:outline-ring shrink-0 focus-visible:outline-2"
              >
                {avatar}
              </Link>
            ) : (
              <span className="shrink-0">{avatar}</span>
            ))}

          <div className="min-w-0 flex-1">
            <div className="flex flex-wrap items-center gap-x-2">
              {!author ? null : author.href ? (
                <Link
                  href={author.href}
                  className="text-foreground hover:text-primary focus-visible:outline-ring inline-flex min-h-11 items-center font-medium break-words transition-colors focus-visible:outline-2"
                >
                  {author.name}
                </Link>
              ) : (
                <span className="text-foreground font-medium">
                  {author.name}
                </span>
              )}
              {byline}
            </div>
            {badges ? (
              <div className="flex flex-wrap items-center gap-2">{badges}</div>
            ) : null}
          </div>
        </div>

        <div className="mt-2 sm:pl-14">
          {reason ? (
            <p className="text-muted-foreground mb-1 flex items-center gap-1.5 font-mono text-xs">
              {reason}
            </p>
          ) : null}
          {title && href ? (
            <h3 id={titleId} className="text-lg font-semibold break-words">
              <Link
                href={href}
                className="text-foreground hover:text-primary focus-visible:outline-ring -my-2 block py-2 transition-colors focus-visible:outline-2"
              >
                {title}
              </Link>
            </h3>
          ) : null}
          {summary ? (
            <div className="text-foreground mt-1 line-clamp-3 break-words">
              {summary}
            </div>
          ) : null}
          {children}
          {chips ? (
            <div className="mt-3 flex flex-wrap gap-2">{chips}</div>
          ) : null}
          {meta ? (
            <div className="text-muted-foreground mt-3 flex flex-wrap items-center gap-x-4 gap-y-2 text-sm [&>*]:min-w-0 [&>*]:break-words">
              {meta}
            </div>
          ) : null}
          <footer
            className={cn(
              "mt-4 flex flex-col gap-2 sm:flex-row sm:items-center [&_a]:min-h-11 [&_button]:min-h-11",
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
