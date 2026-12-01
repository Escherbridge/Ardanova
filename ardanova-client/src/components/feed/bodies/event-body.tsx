import { ActivityStrip } from "./activity-strip";
import { BodyText, BodyTitle, EventWhen } from "./body-parts";
import type { FeedBodyProps } from "./types";

/** The event title and when it starts. */
export function EventBody({ card }: FeedBodyProps) {
  const title = card.title?.trim() || card.event?.title;
  return (
    <>
      {title ? <BodyTitle>{title}</BodyTitle> : null}
      {card.event ? <EventWhen startsAt={card.event.startsAt} /> : null}
      {card.bodyIsUserWritten && card.body ? (
        <BodyText>{card.body}</BodyText>
      ) : null}
      <ActivityStrip card={card} />
    </>
  );
}
