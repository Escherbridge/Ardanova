import {
  activityAge,
  activityLinesOf,
  type ActivityLineOptions,
} from "~/lib/feed/card-facts";
import type { FeedKitCard } from "~/lib/feed/types";

/** The latest one to three activity lines in plain words, newest first: "Ana completed this · 2h". */
export function ActivityStrip({
  card,
  ...options
}: { card: FeedKitCard } & ActivityLineOptions) {
  const lines = activityLinesOf(card, options);
  if (lines.length === 0) return null;
  return (
    <ul aria-label="Recent activity" className="mt-3 space-y-1">
      {lines.map((line) => (
        <li
          key={line.key}
          className="text-muted-foreground flex gap-1.5 text-sm"
        >
          <span className="line-clamp-2 min-w-0 break-words">{line.text}</span>{" "}
          <span aria-hidden>·</span>{" "}
          <time
            dateTime={line.occurredAt}
            suppressHydrationWarning
            className="shrink-0"
          >
            {activityAge(line.occurredAt)}
          </time>
        </li>
      ))}
    </ul>
  );
}
