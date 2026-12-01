import { ActivityStrip } from "./activity-strip";
import { BodyText, BodyTitle } from "./body-parts";
import type { FeedBodyProps } from "./types";

/** The title only: the card carries no tally and no close time, so the outcome is the frame's state badge. */
export function ProposalBody({ card }: FeedBodyProps) {
  const title = card.title?.trim();
  return (
    <>
      {title ? <BodyTitle>{title}</BodyTitle> : null}
      {card.bodyIsUserWritten && card.body ? (
        <BodyText>{card.body}</BodyText>
      ) : null}
      <ActivityStrip card={card} />
    </>
  );
}
