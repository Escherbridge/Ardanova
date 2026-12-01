import { BodyText, EventWhen, FundingMark } from "./body-parts";
import { NoteBody } from "./note-body";
import type { FeedBodyProps } from "./types";

/** Legacy post types (a NOTE subject with an older PostType): the note anatomy plus the one block the type carried. */
export function FundingLegacyBody({ card }: FeedBodyProps) {
  return (
    <>
      <NoteBody card={card} />
      {card.funding ? <FundingMark percent={card.funding.percent} /> : null}
    </>
  );
}

export function EventLegacyBody({ card }: FeedBodyProps) {
  return (
    <>
      <NoteBody card={card} />
      {card.event ? <EventWhen startsAt={card.event.startsAt} /> : null}
    </>
  );
}

export function LaunchLegacyBody({ card }: FeedBodyProps) {
  return (
    <>
      <NoteBody card={card} />
      {card.project?.summary ? (
        <BodyText className="text-muted-foreground mt-2 text-sm">
          {card.project.summary}
        </BodyText>
      ) : null}
    </>
  );
}
