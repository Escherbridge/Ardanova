import type { ReactNode } from "react";
import {
  Briefcase,
  CalendarDays,
  ListChecks,
  MessageSquare,
  Package,
  Rocket,
  ShieldQuestion,
  Sprout,
  StickyNote,
  Target,
  Users,
  Vote,
  type LucideIcon,
} from "lucide-react";

import {
  EventBody,
  EventLegacyBody,
  FundingLegacyBody,
  GuildBody,
  LaunchLegacyBody,
  MemberBody,
  NoteBody,
  OpportunityBody,
  ProductBody,
  ProjectBody,
  ProposalBody,
  TaskBody,
  type FeedBodyProps,
} from "~/components/feed/bodies";

import { isHelpAsk, stateCodeOf, subjectKindOf } from "./card-facts";
import { helpBadgeOf, stateBadgeOf, type FeedObjectState } from "./state-tones";
import type {
  FeedKitCard,
  FeedPriority,
  FeedSubjectKind,
  KnownFeedPostType,
} from "./types";

/** How a legacy post type renders: the attachment it carries and the action family it offers. */
export type FeedCardKind =
  | "post"
  | "help"
  | "work"
  | "funding"
  | "opportunity"
  | "event"
  | "launch"
  | "discussion";

/** PostType -> renderer kind. `satisfies` makes a PostType added to the contract a compile error here. */
export const FEED_CARD_REGISTRY = {
  POST: "post",
  PROJECT_UPDATE: "post",
  GUILD_ACTIVITY: "post",
  GUILD_UPDATE: "post",
  GUILD_FOUNDED: "post",
  MEMBER_JOINED: "post",
  PROPOSAL: "post",
  SHOP_ITEM: "post",
  HELP_WANTED: "help",
  TASK_COMPLETED: "work",
  MILESTONE: "work",
  FUNDING_PROGRESS: "funding",
  OPPORTUNITY_OPENED: "opportunity",
  OPPORTUNITY_UPDATE: "opportunity",
  EVENT_SCHEDULED: "event",
  PROJECT_LAUNCHED: "launch",
  DISCUSSION: "discussion",
} as const satisfies Record<KnownFeedPostType, FeedCardKind>;

export const KNOWN_FEED_POST_TYPES = Object.keys(
  FEED_CARD_REGISTRY,
) as KnownFeedPostType[];

export function isKnownFeedPostType(code: string): code is KnownFeedPostType {
  return Object.hasOwn(FEED_CARD_REGISTRY, code);
}

/** Tolerant reader: a PostType this client does not know renders as a plain post. */
export function feedCardKindOf(postType: string): FeedCardKind {
  return isKnownFeedPostType(postType) ? FEED_CARD_REGISTRY[postType] : "post";
}

/** What the frame needs to draw one kind of card; see components/feed/AGENTS.md §Unified card. */
export interface FeedObjectSpec {
  /** The kind label in the meta row ("Task"). */
  label: string;
  icon: LucideIcon;
  Body: (props: FeedBodyProps) => ReactNode;
  /** At most one state badge. */
  stateOf: (card: FeedKitCard) => FeedObjectState | null;
  priorityOf: (card: FeedKitCard) => FeedPriority;
}

const raisedWhenServerSaysSo = (card: FeedKitCard): FeedPriority =>
  card.priority === "raised" ? "raised" : "normal";

const fromState = (card: FeedKitCard) => stateBadgeOf(card);

const spec = (
  label: string,
  icon: LucideIcon,
  Body: FeedObjectSpec["Body"],
  stateOf: FeedObjectSpec["stateOf"] = fromState,
): FeedObjectSpec => ({
  label,
  icon,
  Body,
  stateOf,
  priorityOf: raisedWhenServerSaysSo,
});

/** An open task that is asking for help reads "Help requested" (signal); otherwise its own state. */
function taskState(card: FeedKitCard): FeedObjectState | null {
  const code = stateCodeOf(card);
  const stillOpen = code
    ? code === "OPEN" || code === "REOPENED"
    : card.task?.state === "OPEN";
  if (isHelpAsk(card) && stillOpen) {
    return { label: "Help requested", tone: "signal" };
  }
  return stateBadgeOf(card) ?? helpBadgeOf(card);
}

/** Subject kind -> spec. A kind added to the contract is a compile error until it is mapped. */
export const FEED_OBJECTS = {
  NOTE: spec("Note", StickyNote, NoteBody),
  TASK: spec("Task", ListChecks, TaskBody, taskState),
  PROJECT: spec("Project", Rocket, ProjectBody),
  OPPORTUNITY: spec("Opportunity", Briefcase, OpportunityBody),
  EVENT: spec("Event", CalendarDays, EventBody),
  GUILD: spec("Guild", Users, GuildBody),
  PROPOSAL: spec("Proposal", Vote, ProposalBody),
  PRODUCT: spec("Product", Package, ProductBody),
  MEMBER: spec("Member", Sprout, MemberBody),
} as const satisfies Record<FeedSubjectKind, FeedObjectSpec>;

/** Legacy PostType kinds (a NOTE subject): the anatomy they always had, now inside the one frame. */
export const LEGACY_FEED_OBJECTS = {
  post: FEED_OBJECTS.NOTE,
  help: spec("Ask", ShieldQuestion, NoteBody, helpBadgeOf),
  work: spec("Work", ListChecks, NoteBody),
  funding: spec("Funding", Target, FundingLegacyBody),
  opportunity: spec("Opportunity", Briefcase, NoteBody),
  event: spec("Event", CalendarDays, EventLegacyBody),
  launch: spec("Launch", Rocket, LaunchLegacyBody),
  discussion: spec("Discussion", MessageSquare, NoteBody),
} as const satisfies Record<FeedCardKind, FeedObjectSpec>;

/**
 * The spec for a card. The subject decides when it names an object; a NOTE (or a subject this client does not
 * know) falls back to the legacy PostType kind, and an unknown PostType to a plain note. Never reads `postType`
 * to decide what an object card says: a task card is TASK_COMPLETED whatever its state.
 */
export function feedObjectOf(card: FeedKitCard): FeedObjectSpec {
  const subjectKind = subjectKindOf(card);
  if (subjectKind !== "NOTE") return FEED_OBJECTS[subjectKind];
  return LEGACY_FEED_OBJECTS[feedCardKindOf(card.postType)];
}
