import { HashtagText } from "~/components/hashtags";
import { cn } from "~/lib/utils";

import { PostMediaStrip } from "~/components/media/post-media-strip";

import { ActivityStrip } from "./activity-strip";
import { BodyTitle } from "./body-parts";
import type { FeedBodyProps } from "./types";

/** A person's note shows their words in full; a legacy system line (no author words) shows muted over its title. */
export function NoteBody({ card }: FeedBodyProps) {
  if (!card.bodyIsUserWritten) {
    return (
      <div className="mt-3">
        <p className="text-muted-foreground text-sm">{card.body}</p>
        {card.title ? (
          <p className="mt-0.5 text-base leading-snug font-semibold">
            {card.title}
          </p>
        ) : null}
        <ActivityStrip card={card} />
      </div>
    );
  }
  return (
    <>
      {card.title ? (
        <BodyTitle>
          <HashtagText text={card.title} />
        </BodyTitle>
      ) : null}
      <div
        className={cn(
          "text-[15px] leading-relaxed break-words whitespace-pre-wrap",
          card.title ? "mt-1.5" : "mt-3",
        )}
      >
        <HashtagText text={card.body} />
      </div>
      <PostMediaStrip media={card.media} />
      <ActivityStrip card={card} />
    </>
  );
}
