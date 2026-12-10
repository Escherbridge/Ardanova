import type { CSSProperties, ReactNode } from "react";
import { CornerDownRight } from "lucide-react";

import { HashtagList } from "~/components/hashtags";
import { cn } from "~/lib/utils";

import { feedCardMetaParts, type FeedCardMetaProps } from "./feed-card-meta";
import { FeedItemCard, type FeedCardDensity } from "./feed-item-card";

export interface FeedCardFrameProps extends FeedCardMetaProps {
  /** Red left rule: a raised card (state change in the boost window) or a legacy help ask. */
  ruled: boolean;
  reason: string | null;
  body: ReactNode;
  tags: readonly string[];
  /** Names for tags the Tag table knows, by slug. */
  tagLabels?: Readonly<Record<string, string>>;
  /** Footer, left: counters and the like toggle. */
  counters: ReactNode;
  /** Footer, right: the one primary action (and a help ask's Message). */
  actions: ReactNode;
  /** Mounted only while the reply action is open. */
  reply: ReactNode;
  position?: number;
  setSize?: number;
  density?: FeedCardDensity;
  style?: CSSProperties;
  className?: string;
}

/** The stream card: `FeedItemCard` (the one card every surface shares) fed by the registry's meta, body and footer. */
export function FeedCardFrame({
  ruled,
  reason,
  body,
  tags,
  tagLabels,
  counters,
  actions,
  reply,
  position,
  setSize,
  density,
  style,
  className,
  ...meta
}: FeedCardFrameProps) {
  const { card, ids, raised, state } = meta;
  const { leading, byline, badges } = feedCardMetaParts(meta);
  return (
    <FeedItemCard
      leading={leading}
      byline={byline}
      badges={badges}
      reason={
        reason ? (
          <>
            <CornerDownRight aria-hidden className="size-3.5 shrink-0" />
            <span className="truncate">{reason}</span>
          </>
        ) : null
      }
      chips={
        tags.length > 0 ? (
          <HashtagList tags={tags} labels={tagLabels} />
        ) : undefined
      }
      counters={counters}
      action={actions}
      reply={reply}
      ruled={ruled}
      density={density}
      style={style}
      className={cn(
        "focus-visible:outline-ring focus-visible:outline-2 focus-visible:-outline-offset-2",
        className,
      )}
      articleProps={{
        "aria-labelledby": [
          !meta.hideAuthorName && ids.author,
          ids.kind,
          ids.time,
          raised && ids.updated,
        ]
          .filter(Boolean)
          .join(" "),
        "aria-describedby": ids.body,
        "aria-posinset": position,
        "aria-setsize": setSize,
        tabIndex: -1,
        "data-subject-kind": card.subject?.kind ?? "NOTE",
        "data-state": state?.label,
        "data-priority": raised ? "raised" : undefined,
      }}
    >
      <div id={ids.body}>{body}</div>
    </FeedItemCard>
  );
}
