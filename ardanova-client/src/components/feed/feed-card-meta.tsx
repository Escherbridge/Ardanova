import Link from "next/link";
import type { LucideIcon } from "lucide-react";

import { formatNoteAge } from "~/components/feed/field-note-audience";
import { Avatar, AvatarFallback, AvatarImage } from "~/components/ui/avatar";
import { isOwnSubjectCard } from "~/lib/feed/card-facts";
import { feedRoutes } from "~/lib/feed/routes";
import type { FeedObjectState } from "~/lib/feed/state-tones";
import type { FeedKitCard, FeedSubject } from "~/lib/feed/types";

import { FeedStateBadge } from "./feed-state-badge";
import { SubjectChip, type FollowToggleHandler } from "./subject-chip";

export interface FeedCardIds {
  author: string;
  kind: string;
  time: string;
  updated: string;
  body: string;
  replies: string;
}

export interface FeedCardMetaProps {
  card: FeedKitCard;
  ids: FeedCardIds;
  kindLabel: string;
  KindIcon: LucideIcon;
  state: FeedObjectState | null;
  raised: boolean;
  subject: FeedSubject | null;
  following: boolean;
  onToggleFollow?: FollowToggleHandler;
  followPending?: boolean;
  /** Where the author links: the person page by default; null where the author is not a person (a guild). */
  authorHref?: string | null;
  /** Avatar only; the author name is left out (and out of the card's accessible name). */
  hideAuthorName?: boolean;
  /** Leaves the time slot out where the row has no honest time (a market row with no recorded activity). */
  hideTime?: boolean;
}

/**
 * The fixed meta slots, handed to `FeedItemCard`: `leading` (avatar), `byline` (author, KIND LABEL with its icon,
 * time, subject chip) and `badges` (at most one state badge). Every slot carries `data-meta` so the order is
 * testable and the same on every card.
 */
export function feedCardMetaParts({
  card,
  ids,
  kindLabel,
  KindIcon,
  state,
  raised,
  subject,
  following,
  onToggleFollow,
  followPending,
  authorHref,
  hideAuthorName,
  hideTime,
}: FeedCardMetaProps) {
  const authorName = card.author.name?.trim() || "Someone";
  const ownSubject = isOwnSubjectCard(card);
  const leading = (
    <span data-meta="avatar" className="shrink-0">
      <Avatar className="border-border size-11 border-2 group-data-[density=compact]/card:size-8">
        {card.author.image ? (
          <AvatarImage src={card.author.image} alt="" />
        ) : null}
        <AvatarFallback className="font-mono text-xs font-semibold">
          {initialsOf(authorName)}
        </AvatarFallback>
      </Avatar>
    </span>
  );
  const byline = (
    <>
      {hideAuthorName ? null : authorHref === null ? (
        <span
          id={ids.author}
          data-meta="author"
          className="text-foreground inline-flex min-h-11 max-w-[12rem] items-center truncate font-medium"
        >
          {authorName}
        </span>
      ) : (
        <Link
          id={ids.author}
          data-meta="author"
          href={authorHref ?? feedRoutes.person(card.author.id)}
          className="text-foreground hover:text-primary focus-visible:outline-ring inline-flex min-h-11 max-w-[12rem] items-center truncate font-medium transition-colors focus-visible:outline-2"
        >
          {authorName}
        </Link>
      )}
      <span
        id={ids.kind}
        data-meta="kind"
        className="text-muted-foreground inline-flex items-center gap-1 font-mono text-xs tracking-[0.08em] uppercase"
      >
        <KindIcon aria-hidden className="size-3.5 shrink-0" />
        {kindLabel}
      </span>
      {hideTime ? (
        <span id={ids.time} className="sr-only" />
      ) : (
        <time
          id={ids.time}
          data-meta="time"
          dateTime={card.occurredAt}
          suppressHydrationWarning
          className="text-muted-foreground font-mono text-xs"
        >
          {formatNoteAge(card.occurredAt)}
        </time>
      )}
      {raised ? (
        <span id={ids.updated} className="sr-only">
          Updated
        </span>
      ) : null}
      {subject && (!ownSubject || (onToggleFollow && !card.viewer.isMember)) ? (
        <span data-meta="subject" className="min-w-0">
          <SubjectChip
            subject={subject}
            showName={!ownSubject}
            following={following}
            onToggleFollow={card.viewer.isMember ? undefined : onToggleFollow}
            pending={followPending}
          />
        </span>
      ) : null}
    </>
  );
  const badges = state ? (
    <span data-meta="state">
      <FeedStateBadge state={state} />
    </span>
  ) : null;
  return { leading, byline, badges };
}

function initialsOf(name: string): string {
  const parts = name.split(/\s+/).filter(Boolean);
  const letters =
    parts.length > 1 ? [parts[0], parts[parts.length - 1]] : parts;
  return (
    letters.map((part) => part?.charAt(0).toUpperCase() ?? "").join("") || "?"
  );
}
