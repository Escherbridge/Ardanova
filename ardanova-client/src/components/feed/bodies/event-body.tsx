import { ActivityStrip } from "./activity-strip";
import { BodyText, BodyTitle, EventWhen } from "./body-parts";
import type { FeedBodyProps } from "./types";

/** The event title, when it runs and where (the card's detail, else the link's start time). */
export function EventBody({ card }: FeedBodyProps) {
  const title = card.title?.trim() || card.event?.title;
  const detail = card.detail?.event;
  const startsAt = detail?.startsAt ?? card.event?.startsAt;
  return (
    <>
      {title ? <BodyTitle>{title}</BodyTitle> : null}
      {startsAt ? (
        <EventWhen
          startsAt={startsAt}
          endsAt={detail?.endsAt}
          location={detail?.location}
        />
      ) : null}
      {card.bodyIsUserWritten && card.body ? (
        <BodyText>{card.body}</BodyText>
      ) : null}
      <ActivityStrip card={card} />
    </>
  );
}
