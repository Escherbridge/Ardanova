import type { StateTone } from "~/components/ui/state-badge";

export type EventState = "scheduled" | "live" | "ended";

export const EVENT_STATE_LABEL: Record<EventState, string> = {
  scheduled: "Scheduled",
  live: "Live",
  ended: "Ended",
};

/** In-progress and upcoming events read as "system"; ended events are neutral. */
export const EVENT_STATE_TONE: Record<EventState, StateTone> = {
  scheduled: "system",
  live: "system",
  ended: "neutral",
};

/** Where an event is in time: not started, running, or over. */
export function eventStateAt(start: Date, end: Date, now: number): EventState {
  if (now < start.getTime()) return "scheduled";
  if (now <= end.getTime()) return "live";
  return "ended";
}
