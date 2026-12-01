import { StateBadge } from "~/components/ui/state-badge";
import type { FeedObjectState } from "~/lib/feed/state-tones";

/** The card's one state badge; the tone comes from lib/feed/state-tones.ts, never chosen here. */
export function FeedStateBadge({ state }: { state: FeedObjectState }) {
  return (
    <span data-feed-state="" className="inline-flex shrink-0">
      <StateBadge tone={state.tone}>{state.label}</StateBadge>
    </span>
  );
}
