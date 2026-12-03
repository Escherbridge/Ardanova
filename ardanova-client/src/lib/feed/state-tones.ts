import type { StateTone } from "~/components/ui/state-badge";

import { normalizeStateCode } from "./card-facts";
import type { FeedKitCard } from "./types";

/** The one table mapping an object's state code to a badge tone; see components/feed/AGENTS.md §State tones. */
const TONE_BY_STATE: Record<string, StateTone> = {
  // open / proposed / scheduled / in progress / in review / live
  OPEN: "system",
  OPENED: "system",
  PROPOSED: "system",
  SCHEDULED: "system",
  IN_PROGRESS: "system",
  IN_REVIEW: "system",
  LIVE: "system",
  REOPENED: "system",
  LISTED: "system",
  PUBLISHED: "system",
  // blocked / needs you / help requested
  BLOCKED: "signal",
  NEEDS_YOU: "signal",
  HELP_REQUESTED: "signal",
  // done / funded / passed / filled
  COMPLETED: "success",
  DONE: "success",
  FUNDED: "success",
  FUNDING_100: "success",
  PASSED: "success",
  EXECUTED: "success",
  FILLED: "success",
  VERIFIED: "success",
  MILESTONE_COMPLETED: "success",
  // closing soon
  CLOSING_SOON: "warning",
  // rejected / failed / cancelled
  REJECTED: "danger",
  FAILED: "danger",
  CANCELLED: "danger",
  // picked up / closed / ended
  CLAIMED: "neutral",
  PICKED_UP: "neutral",
  CLOSED: "neutral",
  ENDED: "neutral",
  EXPIRED: "neutral",
  UNLISTED: "neutral",
};

/** A funding mark short of 100% is progress under way; anything unknown is quiet (neutral), never an alarm. */
export function stateToneOf(code: string): StateTone {
  const normalized = normalizeStateCode(code);
  if (/^FUNDING_\d+$/.test(normalized) && normalized !== "FUNDING_100") {
    return "system";
  }
  return TONE_BY_STATE[normalized] ?? "neutral";
}

export interface FeedObjectState {
  label: string;
  tone: StateTone;
}

/** The card's `state` as a badge; an empty label falls back to a sentence-case code, never the raw code. */
export function stateBadgeOf(card: FeedKitCard): FeedObjectState | null {
  if (!card.state) return null;
  const label =
    card.state.label.trim() ||
    normalizeStateCode(card.state.code)
      .toLowerCase()
      .replace(/_/g, " ")
      .replace(/^./, (letter) => letter.toUpperCase());
  return { label, tone: stateToneOf(card.state.code) };
}

/** The state chip on a legacy help ask: Open / Picked up by X / Done; null without task facts. */
export function helpStateOf(card: FeedKitCard): {
  tone: "open" | "picked-up" | "done";
  label: string;
} | null {
  const task = card.task;
  if (!task) return null;
  switch (task.state) {
    case "OPEN":
      return { tone: "open", label: "Open" };
    case "PICKED_UP":
      return {
        tone: "picked-up",
        label: task.assigneeName
          ? `Picked up by ${task.assigneeName}`
          : "Picked up",
      };
    case "DONE":
      return { tone: "done", label: "Done" };
    default:
      return null;
  }
}

const HELP_TONES: Record<"open" | "picked-up" | "done", StateTone> = {
  open: "system",
  "picked-up": "neutral",
  done: "success",
};

/** helpStateOf as a badge, for cards whose own `state` is absent (legacy help asks). */
export function helpBadgeOf(card: FeedKitCard): FeedObjectState | null {
  const state = helpStateOf(card);
  return state ? { label: state.label, tone: HELP_TONES[state.tone] } : null;
}
