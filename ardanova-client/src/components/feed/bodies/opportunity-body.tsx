import { ActivityStrip } from "./activity-strip";
import { BodyText, BodyTitle } from "./body-parts";
import type { FeedBodyProps } from "./types";

/** The role, plus the poster's own words when they wrote any; the status is the frame's badge. */
export function OpportunityBody({ card }: FeedBodyProps) {
  const role = card.title?.trim() || card.opportunity?.title;
  return (
    <>
      {role ? <BodyTitle>{role}</BodyTitle> : null}
      {card.bodyIsUserWritten && card.body ? (
        <BodyText>{card.body}</BodyText>
      ) : null}
      <ActivityStrip card={card} />
    </>
  );
}
