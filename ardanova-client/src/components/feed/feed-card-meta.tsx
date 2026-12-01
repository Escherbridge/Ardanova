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
}

/**
 * The fixed meta row: avatar, author, KIND LABEL (with its icon), time, subject chip, then at most one state
 * badge at the right. Every slot carries `data-meta` so the order is testable and the same on every card.
 */
export function FeedCardMeta({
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
}: FeedCardMetaProps) {
  const authorName = card.author.name?.trim() || "Someone";
  const ownSubject = isOwnSubjectCard(card);
  return (
    <header className="flex flex-wrap items-center gap-x-2.5 gap-y-2">
      <span data-meta="avatar">
        <Avatar className="border-border size-8 border">
          {card.author.image ? (
            <AvatarImage src={card.author.image} alt="" />
          ) : null}
          <AvatarFallback className="font-mono text-xs font-semibold">
            {initialsOf(authorName)}
          </AvatarFallback>
        </Avatar>
      </span>
      <Link
        id={ids.author}
        data-meta="author"
        href={feedRoutes.person(card.author.id)}
        className="max-w-[12rem] truncate text-sm font-semibold hover:underline"
      >
        {authorName}
      </Link>
      <span
        id={ids.kind}
        data-meta="kind"
        className="text-muted-foreground inline-flex items-center gap-1 font-mono text-xs tracking-[0.08em] uppercase"
      >
        <KindIcon aria-hidden className="size-3.5 shrink-0" />
        {kindLabel}
      </span>
      <time
        id={ids.time}
        data-meta="time"
        dateTime={card.occurredAt}
        suppressHydrationWarning
        className="text-muted-foreground font-mono text-xs"
      >
        {formatNoteAge(card.occurredAt)}
      </time>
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
      {state ? (
        <span data-meta="state" className="ml-auto">
          <FeedStateBadge state={state} />
        </span>
      ) : null}
    </header>
  );
}

function initialsOf(name: string): string {
  const parts = name.split(/\s+/).filter(Boolean);
  const letters =
    parts.length > 1 ? [parts[0], parts[parts.length - 1]] : parts;
  return (
    letters.map((part) => part?.charAt(0).toUpperCase() ?? "").join("") || "?"
  );
}
