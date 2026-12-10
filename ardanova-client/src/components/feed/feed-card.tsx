"use client";

import { useId, useState, type CSSProperties, type ReactNode } from "react";
import Link from "next/link";
import { MessageSquare } from "lucide-react";

import { hashtagsIn } from "~/components/hashtags";
import { Button } from "~/components/ui/button";
import type { FeedScope } from "~/lib/contracts/feed-contract";
import {
  messageActionFor,
  primaryActionFor,
  type FeedPrimaryAction,
} from "~/lib/feed/primary-action";
import {
  hasOwnIntroduction,
  hasOwnSharedWords,
  stateCodeOf,
  subjectKindOf,
} from "~/lib/feed/card-facts";
import { reasonFragment } from "~/lib/feed/reason";
import { feedCardKindOf, feedObjectOf } from "~/lib/feed/registry";
import { feedSubjectOf } from "~/lib/feed/stream";
import type { FeedKitCard } from "~/lib/feed/types";

import { BodyTitleHref } from "./bodies/body-parts";
import { EventRegisterAction } from "./event-register-action";
import { FeedCardFrame } from "./feed-card-frame";
import type { FeedCardDensity } from "./feed-item-card";
import type { FeedCardIds } from "./feed-card-meta";
import { InlineReply } from "./inline-reply";
import { LikeCount, LikeToggle } from "./like-toggle";
import type { FollowToggleHandler } from "./subject-chip";
import { WithdrawWordsButton } from "./withdraw-words-button";

/** What a list page adds to the same card: its own action and list-only facts. */
export interface FeedCardListing {
  /** The card's one primary action where the row has no feed action of its own (Read note). Wins over the derived one. */
  action?: ReactNode;
  /** A quiet toggle beside the primary action (Follow): never a second primary. */
  secondary?: ReactNode;
  /** Where the title links when the derived action has no link (a note's page). */
  titleHref?: string;
  /** List-only facts under the body (vote bars, attendance, chips). */
  extra?: ReactNode;
  /** `null` where the author has no profile (an event's organizer is a name only). */
  authorHref?: string | null;
  /** Avatar only: the object's title already names it (a guild). */
  hideAuthorName?: boolean;
  /** No time slot (a row with no recorded time). */
  hideTime?: boolean;
}

export interface FeedCardProps {
  card: FeedKitCard;
  /** Set on a list page. Its interactions (like, reply, message, withdraw) need `postBacked`: a row with no feed post has none. */
  listing?: FeedCardListing;
  /** The list row's `card.id` is its object's feed post (`withSocial`), so the card is interactive like the stream's. */
  postBacked?: boolean;
  /** The signed-in reader; enables "Message" on help asks and labels their own replies. */
  viewerId?: string | null;
  /** The reader's display name; with it, a card carrying their own shared words offers "Remove my note". */
  viewerName?: string | null;
  /** The stream's scope, so a reason that restates the page ("From Barn raising" on Barn raising) is dropped. */
  scope?: FeedScope;
  /** Overrides `card.viewer.isFollowing` (FeedStream passes its optimistic state). */
  following?: boolean;
  /** Renders the Follow toggle on the subject chip; omitted for team members regardless. */
  onToggleFollow?: FollowToggleHandler;
  followPending?: boolean;
  /** `compact` for boards and rails; same card, tighter. */
  density?: FeedCardDensity;
  /** 1-based position and total for the ARIA feed pattern; total -1 while more may load. */
  position?: number;
  setSize?: number;
  style?: CSSProperties;
  className?: string;
}

/** One feed card for every object: the registry picks its label, body and state; the frame lays it out. */
export function FeedCard({
  card,
  listing,
  postBacked = false,
  viewerId,
  viewerName,
  scope,
  following,
  onToggleFollow,
  followPending,
  density,
  position,
  setSize,
  style,
  className,
}: FeedCardProps) {
  const baseId = useId();
  // A stream card is always a post; a list row only once it carries its object's post.
  const interactive = !listing || postBacked;
  const [replyOpen, setReplyOpen] = useState(false);
  const [repliesSent, setRepliesSent] = useState(0);

  const object = feedObjectOf(card);
  const action = primaryActionFor(card, viewerId);
  const message = messageActionFor(card, viewerId);
  const subject = feedSubjectOf(card);
  const raised = object.priorityOf(card) === "raised";
  // A legacy HELP_WANTED row keeps the red rule it always had.
  const legacyAsk =
    subjectKindOf(card) === "NOTE" && feedCardKindOf(card.postType) === "help";

  const authorName = card.author.name?.trim() || "Someone";
  // Chips only for tags the visible copy does not already link inline.
  const linkedInline = card.bodyIsUserWritten
    ? hashtagsIn(`${card.title ?? ""}\n${card.body}`)
    : new Set<string>();
  const extraTags = card.hashtags.filter((tag) => !linkedInline.has(tag));
  // Labels ride on the card (no extra request); a slug the Tag table lacks keeps its raw hashtag.
  const tagLabels = Object.fromEntries(
    (card.tags ?? []).map((tag) => [tag.slug, tag.label]),
  );
  const replies = card.counters.replies + repliesSent;
  const titleHref =
    listing?.titleHref ?? (action.kind === "link" ? action.href : null);
  // A signed-in reader registers for an upcoming event in place, on every surface.
  const registerEventId =
    viewerId && subjectKindOf(card) === "EVENT" && stateCodeOf(card) !== "ENDED"
      ? (card.subject?.id ?? card.event?.id ?? null)
      : null;

  const ids: FeedCardIds = {
    author: `${baseId}-author`,
    kind: `${baseId}-kind`,
    time: `${baseId}-time`,
    updated: `${baseId}-updated`,
    body: `${baseId}-body`,
    replies: `${baseId}-replies`,
  };

  return (
    <FeedCardFrame
      card={card}
      ids={ids}
      kindLabel={object.label}
      KindIcon={object.icon}
      state={object.stateOf(card)}
      raised={raised}
      ruled={raised || legacyAsk}
      subject={subject}
      following={following ?? card.viewer.isFollowing}
      onToggleFollow={onToggleFollow}
      followPending={followPending}
      reason={reasonFragment(card, scope)}
      authorHref={listing?.authorHref}
      hideAuthorName={listing?.hideAuthorName}
      hideTime={listing?.hideTime}
      density={density}
      body={
        <BodyTitleHref.Provider value={titleHref}>
          <object.Body card={card} />
          {listing?.extra}
        </BodyTitleHref.Provider>
      }
      tags={extraTags}
      tagLabels={tagLabels}
      position={position}
      setSize={setSize}
      style={style}
      className={className}
      counters={
        !interactive ? null : (
          <>
            {/* Signed-in readers approve others' cards; the author and a signed-out reader see the count only. */}
            {viewerId && viewerId !== card.author.id ? (
              <LikeToggle
                postId={card.id}
                likes={card.counters.likes}
                subjectName={`${authorName}'s post`}
              />
            ) : (
              <LikeCount likes={card.counters.likes} />
            )}
            <ReplyCount replies={replies} />
          </>
        )
      }
      actions={
        !interactive ? (
          <>
            {listing?.secondary}
            {listing?.action ??
              // A row with no post has nothing to reply to: a reply action (no page to link) draws nothing.
              (action.kind === "reply" ? null : (
                <PrimaryAction
                  action={action}
                  registerEventId={registerEventId}
                  replyOpen={false}
                  repliesId={ids.replies}
                  onToggleReply={() => undefined}
                />
              ))}
          </>
        ) : (
          <>
            {viewerId && hasOwnSharedWords(card, viewerName) ? (
              <WithdrawWordsButton cardId={card.id} />
            ) : null}
            {hasOwnIntroduction(card, viewerId) ? (
              <WithdrawWordsButton cardId={card.id} words="introduction" />
            ) : null}
            {message ? (
              <Button asChild variant="ghost" size="sm">
                {/* The name starts with the visible label (WCAG 2.5.3). */}
                <Link
                  href={message.href}
                  aria-label={`${message.label} ${message.recipientName}`}
                >
                  {message.label}
                </Link>
              </Button>
            ) : null}
            <PrimaryAction
              action={action}
              registerEventId={registerEventId}
              replyOpen={replyOpen}
              repliesId={ids.replies}
              onToggleReply={() => setReplyOpen((open) => !open)}
            />
          </>
        )
      }
      reply={
        replyOpen && action.kind === "reply" ? (
          <InlineReply
            postId={card.id}
            panelId={ids.replies}
            placeholder={replyPlaceholder(card, action)}
            viewerId={viewerId}
            askerId={card.author.id}
            askerName={card.author.name}
            onSent={() => setRepliesSent((count) => count + 1)}
          />
        ) : null
      }
    />
  );
}

function replyPlaceholder(card: FeedKitCard, action: FeedPrimaryAction) {
  if (action.label === "Say hello") return "Say hello";
  return feedCardKindOf(card.postType) === "help"
    ? "How can you help?"
    : "What do you think?";
}

/** The single primary action; `data-primary-action` marks it so tests can prove there is exactly one. */
function PrimaryAction({
  action,
  registerEventId,
  replyOpen,
  repliesId,
  onToggleReply,
}: {
  action: FeedPrimaryAction;
  registerEventId: string | null;
  replyOpen: boolean;
  repliesId: string;
  onToggleReply: () => void;
}) {
  if (registerEventId) return <EventRegisterAction eventId={registerEventId} />;
  if (action.kind === "reply") {
    return (
      <Button
        type="button"
        size="sm"
        variant="outline"
        data-primary-action=""
        aria-expanded={replyOpen}
        aria-controls={replyOpen ? repliesId : undefined}
        onClick={onToggleReply}
      >
        {action.label}
      </Button>
    );
  }
  return (
    <Button
      asChild
      size="sm"
      variant={action.emphasis === "strong" ? "default" : "outline"}
    >
      <Link href={action.href} data-primary-action="">
        {action.label}
      </Link>
    </Button>
  );
}

/** The raw reply count, shown small and only when non-zero; never ranked on or styled as a quality signal. */
function ReplyCount({ replies }: { replies: number }) {
  if (replies <= 0) return null;
  return (
    <span className="inline-flex items-center gap-1">
      <MessageSquare aria-hidden className="size-3" />
      {replies}{" "}
      <span className="sr-only">{replies === 1 ? "reply" : "replies"}</span>
    </span>
  );
}
