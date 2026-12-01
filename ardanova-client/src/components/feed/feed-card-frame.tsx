import type { CSSProperties, ReactNode } from "react";
import { CornerDownRight } from "lucide-react";

import { HashtagList } from "~/components/hashtags";
import { cn } from "~/lib/utils";

import { FeedCardMeta, type FeedCardMetaProps } from "./feed-card-meta";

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
  style?: CSSProperties;
  className?: string;
}

/**
 * The one frame every card shares: meta row, optional reason line, per-object body, tags, footer with
 * counters and exactly one primary action. Layout and accessibility only; FeedCard wires the data.
 */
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
  style,
  className,
  ...meta
}: FeedCardFrameProps) {
  const { card, ids, raised, state } = meta;
  return (
    <article
      aria-labelledby={[ids.author, ids.kind, ids.time, raised && ids.updated]
        .filter(Boolean)
        .join(" ")}
      aria-describedby={ids.body}
      aria-posinset={position}
      aria-setsize={setSize}
      tabIndex={-1}
      data-subject-kind={card.subject?.kind ?? "NOTE"}
      data-state={state?.label}
      data-priority={raised ? "raised" : undefined}
      style={style}
      className={cn(
        "bg-card border-border focus-visible:outline-ring relative min-w-0 border px-4 py-4 focus-visible:outline-2 focus-visible:-outline-offset-2 sm:px-5",
        ruled && "border-l-primary border-l-[3px]",
        className,
      )}
    >
      <FeedCardMeta {...meta} />

      {reason ? (
        <p className="text-muted-foreground mt-2 flex items-center gap-1.5 font-mono text-xs">
          <CornerDownRight aria-hidden className="size-3.5 shrink-0" />
          <span className="truncate">{reason}</span>
        </p>
      ) : null}

      <div id={ids.body}>{body}</div>

      <HashtagList tags={tags} labels={tagLabels} className="mt-3" />

      <footer className="mt-3 flex flex-wrap items-center justify-between gap-x-3 gap-y-2">
        <div className="text-muted-foreground flex items-center gap-3 font-mono text-xs">
          {counters}
        </div>
        <div className="flex items-center gap-2">{actions}</div>
      </footer>

      {reply}
    </article>
  );
}
