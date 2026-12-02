import type { FeedSubjectKind } from "~/lib/contracts/feed-contract";

import type { FeedCardActivity, FeedKitCard } from "./types";

/** Pure facts read off a card's subject, state and activity. See components/feed/AGENTS.md §Unified card. */

const SUBJECT_KINDS: readonly string[] = [
  "NOTE",
  "PROJECT",
  "TASK",
  "OPPORTUNITY",
  "EVENT",
  "GUILD",
  "PROPOSAL",
  "PRODUCT",
  "MEMBER",
];

/** The card's subject kind; absent or unrecognised reads as NOTE (the tolerant reader). */
export function subjectKindOf(card: FeedKitCard): FeedSubjectKind {
  const kind: string | undefined = card.subject?.kind;
  return kind && SUBJECT_KINDS.includes(kind)
    ? (kind as FeedSubjectKind)
    : "NOTE";
}

/** A project or guild card: its title already names the project or guild the subject chip would name. */
export function isOwnSubjectCard(card: FeedKitCard): boolean {
  const kind = subjectKindOf(card);
  return kind === "PROJECT" || kind === "GUILD";
}

/** The subject id the card's own object page is keyed by; null for a note. */
export function subjectIdOf(card: FeedKitCard): string | null {
  return subjectKindOf(card) === "NOTE" ? null : (card.subject?.id ?? null);
}

/** Normalises a state code or label ("In review", "IN_REVIEW") to the backend's code form. */
export function normalizeStateCode(code: string): string {
  return code
    .trim()
    .toUpperCase()
    .replace(/[^A-Z0-9]+/g, "_")
    .replace(/^_+|_+$/g, "");
}

export const stateCodeOf = (card: FeedKitCard): string | null =>
  card.state ? normalizeStateCode(card.state.code) : null;

/** A task asks for help when its card says so (HELP_REQUESTED activity, or the help-task facts) or it is a legacy HELP_WANTED row. */
export function isHelpAsk(card: FeedKitCard): boolean {
  if (card.postType === "HELP_WANTED") return true;
  if (subjectKindOf(card) !== "TASK") return false;
  return (
    Boolean(card.task) ||
    (card.activity?.latest ?? []).some((item) => item.kind === HELP_REQUESTED)
  );
}

/** The member's own introduction: the newest activity entry that carries words. */
export function introductionOf(
  card: FeedKitCard,
): { text: string; actorName: string | null } | null {
  for (const item of card.activity?.latest ?? []) {
    const text = item.text?.trim();
    if (text) return { text, actorName: item.actorName?.trim() || null };
  }
  return null;
}

/**
 * Whether the reader's own words sit in this card's latest activity: a SHARED entry with text by someone named like
 * them. The contract names the actor but carries no id, so this only decides whether to OFFER "Remove my note"; the
 * server removes only the signed author's words and answers 404 when there are none.
 */
export function hasOwnSharedWords(
  card: FeedKitCard,
  viewerName: string | null | undefined,
): boolean {
  const me = viewerName?.trim().toLowerCase();
  if (!me) return false;
  return (card.activity?.latest ?? []).some(
    (item) =>
      item.kind === "SHARED" &&
      Boolean(item.text?.trim()) &&
      item.actorName?.trim().toLowerCase() === me,
  );
}

/** The reader's own member card while it carries their introduction: the only card they may clear it from. */
export function hasOwnIntroduction(
  card: FeedKitCard,
  viewerId: string | null | undefined,
): boolean {
  return (
    Boolean(viewerId) &&
    subjectKindOf(card) === "MEMBER" &&
    card.subject?.id === viewerId &&
    introductionOf(card) !== null
  );
}

/** Funding progress as a whole percentage: the card's own mark, else the highest FUNDING_n mark in its activity. */
export function fundingPercentOf(card: FeedKitCard): number | null {
  if (card.funding) return card.funding.percent;
  let highest: number | null = null;
  for (const item of card.activity?.latest ?? []) {
    const match = /^FUNDING_(\d{1,3})$/.exec(
      normalizeStateCode(item.state ?? ""),
    );
    const percent = match ? Number(match[1]) : null;
    if (percent !== null && (highest === null || percent > highest)) {
      highest = percent;
    }
  }
  return highest;
}

const HELP_REQUESTED = "HELP_REQUESTED";
const MEMBER_JOINED = "MEMBER_JOINED";
const WEEK_MS = 7 * 24 * 60 * 60 * 1000;

type ActivityItem = FeedCardActivity["latest"][number];

export interface ActivityLine {
  key: string;
  text: string;
  occurredAt: string;
}

export interface ActivityLineOptions {
  /** Kinds a body already shows itself (the help ask), so the strip does not repeat them. */
  omitKinds?: readonly string[];
  /** Entries that carry words (a member's introduction) belong to the body, not the strip. */
  omitWithText?: boolean;
  /** Only these kinds (the body asking for its one line). */
  onlyKinds?: readonly string[];
  now?: number;
}

/** [with an actor, without]: the plain-words sentence for a state change. */
const STATE_PHRASES: Record<string, readonly [string, string]> = {
  OPEN: ["{actor} opened this", "Opened"],
  OPENED: ["{actor} opened this for voting", "Opened for voting"],
  CLAIMED: ["{actor} picked this up", "Picked up"],
  IN_REVIEW: ["{actor} moved this to review", "Moved to review"],
  COMPLETED: ["{actor} completed this", "Completed"],
  REOPENED: ["{actor} reopened this", "Reopened"],
  FILLED: ["{actor} filled this role", "Role filled"],
  CLOSED: ["{actor} closed this", "Closed"],
  SCHEDULED: ["{actor} scheduled this", "Scheduled"],
  LIVE: ["{actor} started this", "Went live"],
  ENDED: ["Ended", "Ended"],
  PASSED: ["Passed", "Passed"],
  REJECTED: ["Rejected", "Rejected"],
  EXECUTED: ["Executed", "Executed"],
  EXPIRED: ["Expired", "Expired"],
  LISTED: ["{actor} listed this", "Listed"],
  UNLISTED: ["Taken off sale", "Taken off sale"],
  PUBLISHED: ["{actor} published this", "Published"],
  FOUNDED: ["{actor} founded this", "Founded"],
  UPDATED: ["{actor} updated this", "Updated"],
  MILESTONE_COMPLETED: ["{actor} completed a milestone", "Milestone completed"],
};

const KIND_PHRASES: Record<string, readonly [string, string]> = {
  [HELP_REQUESTED]: ["{actor} asked for help", "Asked for help"],
  MILESTONE: ["{actor} completed a milestone", "Milestone completed"],
  [MEMBER_JOINED]: ["{actor} joined", "A member joined"],
  PROJECT_ADDED: ["A project was added", "A project was added"],
  UPDATED: ["{actor} updated this", "Updated"],
};

function sentence(
  phrases: readonly [string, string],
  actorName: string | null,
): string {
  return actorName ? phrases[0].replace("{actor}", actorName) : phrases[1];
}

/** One activity entry in plain words, or null when there is nothing honest to say (never a machine code). */
export function describeActivity(item: ActivityItem): string | null {
  const actorName = item.actorName?.trim() || null;
  const text = item.text?.trim();
  if (text) return actorName ? `${actorName}: ${text}` : text;

  const state = item.state ? normalizeStateCode(item.state) : "";
  const funding = /^FUNDING_(\d{1,3})$/.exec(state);
  if (funding) return `Funding passed ${funding[1]}%`;

  const kind = normalizeStateCode(item.kind);
  // A kind that names the event wins over the state it carries (a MILESTONE entry carries MILESTONE_COMPLETED).
  const phrases = KIND_PHRASES[kind] ?? STATE_PHRASES[state];
  return phrases ? sentence(phrases, actorName) : null;
}

/** "2h", "yesterday", "3d": short and calendar-free; older than a month is a date. */
export function activityAge(isoTimestamp: string, now = Date.now()): string {
  const at = new Date(isoTimestamp).getTime();
  if (Number.isNaN(at)) return "";
  const minutes = Math.max(0, Math.round((now - at) / 60_000));
  if (minutes < 1) return "now";
  if (minutes < 60) return `${minutes}m`;
  const hours = Math.round(minutes / 60);
  if (hours < 24) return `${hours}h`;
  const days = Math.round(hours / 24);
  if (days === 1) return "yesterday";
  if (days < 30) return `${days}d`;
  return new Date(at).toLocaleDateString();
}

/**
 * The latest one to three activity lines. Members joining within the last week collapse into one
 * "N members joined this week" line; an actor the contract omits is left out of the sentence.
 */
export function activityLinesOf(
  card: FeedKitCard,
  options: ActivityLineOptions = {},
): ActivityLine[] {
  const now = options.now ?? Date.now();
  const items = (card.activity?.latest ?? [])
    .filter((item) => !options.omitKinds?.includes(item.kind))
    .filter(
      (item) => !options.onlyKinds || options.onlyKinds.includes(item.kind),
    )
    .filter((item) => !(options.omitWithText && item.text?.trim()))
    .slice(0, 3);

  const recentJoins = items.filter(
    (item) =>
      item.kind === MEMBER_JOINED &&
      now - new Date(item.occurredAt).getTime() <= WEEK_MS,
  );
  const collapseJoins = recentJoins.length >= 2;

  const lines: ActivityLine[] = [];
  let collapsed = false;
  items.forEach((item, index) => {
    if (collapseJoins && recentJoins.includes(item)) {
      if (collapsed) return;
      collapsed = true;
      const everyEntryJoined = items.length === recentJoins.length;
      const total =
        everyEntryJoined && (card.activity?.count ?? 0) > recentJoins.length
          ? (card.activity?.count ?? recentJoins.length)
          : recentJoins.length;
      lines.push({
        key: `joined-${index}`,
        text: `${total} members joined this week`,
        occurredAt: item.occurredAt,
      });
      return;
    }
    const text = describeActivity(item);
    if (text) {
      lines.push({
        key: `${item.kind}-${item.state ?? ""}-${item.occurredAt}-${index}`,
        text,
        occurredAt: item.occurredAt,
      });
    }
  });
  return lines;
}
