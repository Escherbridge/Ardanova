import {
  introductionOf,
  stateCodeOf,
  subjectIdOf,
  subjectKindOf,
} from "./card-facts";
import { feedCardKindOf } from "./registry";
import { feedRoutes } from "./routes";
import type { FeedKitCard, FeedSubjectKind } from "./types";

export { helpStateOf } from "./state-tones";

/** The only labels a card's primary action may carry (SR-03 Phase 3 plan §5 seeds, plus one per object kind). */
export type FeedActionLabel =
  | "Reply"
  | "Say hello"
  | "Pick up task"
  | "Apply"
  | "Back this"
  | "Open board"
  | "See events"
  | "Open task"
  | "Open project"
  | "View role"
  | "RSVP"
  | "View event"
  | "Open guild"
  | "Vote"
  | "Open"
  | "View item"
  | "View profile";

/** Exactly one per card: an inline reply on the card, or a link elsewhere. */
export type FeedPrimaryAction =
  | { kind: "reply"; label: "Reply" | "Say hello"; emphasis: "quiet" }
  | {
      kind: "link";
      label: FeedActionLabel;
      href: string;
      emphasis: "quiet" | "strong";
    };

export interface FeedSecondaryAction {
  label: "Message";
  href: string;
}

const INLINE_REPLY: FeedPrimaryAction = {
  kind: "reply",
  label: "Reply",
  emphasis: "quiet",
};

const SAY_HELLO: FeedPrimaryAction = {
  kind: "reply",
  label: "Say hello",
  emphasis: "quiet",
};

const link = (
  label: FeedActionLabel,
  href: string,
  emphasis: "quiet" | "strong" = "quiet",
): FeedPrimaryAction => ({ kind: "link", label, href, emphasis });

/**
 * The card's one primary action, from server-computed facts only (subject, state, viewer, task, links).
 * Never reads reason text. A card that names an object (a subject other than NOTE) is routed by that subject;
 * a NOTE falls back to its legacy PostType. Missing facts fall back to Reply. See components/feed/AGENTS.md §One action.
 */
export function primaryActionFor(
  card: FeedKitCard,
  viewerId?: string | null,
): FeedPrimaryAction {
  const subjectKind = subjectKindOf(card);
  if (subjectKind !== "NOTE") return subjectAction(card, subjectKind, viewerId);
  return legacyAction(card);
}

function subjectAction(
  card: FeedKitCard,
  subjectKind: Exclude<FeedSubjectKind, "NOTE">,
  viewerId: string | null | undefined,
): FeedPrimaryAction {
  const subjectId = subjectIdOf(card);
  const state = stateCodeOf(card);
  switch (subjectKind) {
    case "TASK": {
      const taskId = card.task?.id ?? subjectId;
      if (!taskId) return INLINE_REPLY;
      // canClaim already encodes member + unassigned + not completed + no agreement + escrow NONE (K1's predicate).
      return card.viewer.canClaim
        ? link("Pick up task", feedRoutes.task(taskId), "strong")
        : link("Open task", feedRoutes.task(taskId));
    }
    case "PROJECT":
      return card.project
        ? link("Open project", feedRoutes.project(card.project.slug))
        : INLINE_REPLY;
    case "OPPORTUNITY": {
      if (!card.opportunity) return INLINE_REPLY;
      const href = feedRoutes.opportunity(card.opportunity);
      const taken = state === "FILLED" || state === "CLOSED";
      return taken ? link("View role", href) : link("Apply", href, "strong");
    }
    case "EVENT":
      return state === "ENDED"
        ? link("View event", feedRoutes.events)
        : link("RSVP", feedRoutes.events, "strong");
    case "GUILD":
      return card.guild
        ? link("Open guild", feedRoutes.guild(card.guild.slug))
        : INLINE_REPLY;
    case "PROPOSAL": {
      if (!subjectId) return INLINE_REPLY;
      // routes.ts is another lane's file; move this into feedRoutes when it is next touched.
      const href = `/governance/${encodeURIComponent(subjectId)}`;
      return state === "OPENED"
        ? link("Vote", href, "strong")
        : link("Open", href);
    }
    case "PRODUCT":
      // There is no product page yet: the item lives on its project's page.
      return card.project
        ? link("View item", feedRoutes.project(card.project.slug))
        : INLINE_REPLY;
    case "MEMBER": {
      // A new member who introduced themselves is greeted in place; nobody greets themselves.
      if (introductionOf(card) && viewerId && viewerId !== card.author.id) {
        return SAY_HELLO;
      }
      return link(
        "View profile",
        feedRoutes.person(subjectId ?? card.author.id),
      );
    }
    default:
      return unreachable(subjectKind);
  }
}

function legacyAction(card: FeedKitCard): FeedPrimaryAction {
  const kind = feedCardKindOf(card.postType);
  switch (kind) {
    case "post":
    case "launch":
      return INLINE_REPLY;
    case "help":
      return helpWantedAction(card);
    case "work":
      return card.project
        ? link("Open board", feedRoutes.projectBoard(card.project.slug))
        : INLINE_REPLY;
    case "funding":
      return card.project
        ? link("Back this", feedRoutes.projectInvest(card.project.slug))
        : INLINE_REPLY;
    case "opportunity":
      return card.opportunity
        ? link("Apply", feedRoutes.opportunity(card.opportunity))
        : INLINE_REPLY;
    case "event":
      return link("See events", feedRoutes.events);
    case "discussion":
      return discussionAction(card);
    default:
      return unreachable(kind);
  }
}

/** HELP_WANTED routing (plan §2, Revision 2): first matching row wins. There is no Apply row. */
function helpWantedAction(card: FeedKitCard): FeedPrimaryAction {
  const task = card.task;
  if (!task) return INLINE_REPLY;
  if (task.state === "DONE") {
    return card.project
      ? link("Open board", feedRoutes.projectBoard(card.project.slug))
      : INLINE_REPLY;
  }
  if (task.state === "PICKED_UP") return INLINE_REPLY;
  // canClaim already encodes member + unassigned + not completed + no agreement + escrow NONE (K1's predicate).
  if (card.viewer.canClaim) {
    return link("Pick up task", feedRoutes.task(task.id), "strong");
  }
  return INLINE_REPLY;
}

/** A DISCUSSION card's replies live in its native thread; the API refuses a reply on the card itself. */
function discussionAction(card: FeedKitCard): FeedPrimaryAction {
  const thread = card.thread;
  if (thread?.source === "OPPORTUNITY_COMMENT") {
    const opportunity =
      card.opportunity ??
      (thread.opportunityId ? { id: thread.opportunityId } : null);
    if (opportunity) return link("Reply", feedRoutes.opportunity(opportunity));
  }
  if (card.project) {
    return link("Reply", feedRoutes.projectComments(card.project.slug));
  }
  return INLINE_REPLY;
}

/** "Message" beside a help ask: a draft DM to the asker. Never on your own ask or a finished one. */
export function messageActionFor(
  card: FeedKitCard,
  viewerId: string | null | undefined,
): FeedSecondaryAction | null {
  if (
    subjectKindOf(card) !== "NOTE" ||
    feedCardKindOf(card.postType) !== "help"
  )
    return null;
  if (!viewerId || viewerId === card.author.id) return null;
  if (card.task?.state === "DONE") return null;
  return { label: "Message", href: feedRoutes.chatWith(card.author.id) };
}

function unreachable(value: never): never {
  throw new Error(`Unhandled feed card kind: ${String(value)}`);
}
