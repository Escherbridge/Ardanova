import { ActivityStrip } from "./activity-strip";
import { BodyText, BodyTitle } from "./body-parts";
import type { FeedBodyProps } from "./types";

/** The product name; price and category are not on the card contract, so none is shown. */
export function ProductBody({ card }: FeedBodyProps) {
  const name = card.title?.trim();
  return (
    <>
      {name ? <BodyTitle>{name}</BodyTitle> : null}
      {card.bodyIsUserWritten && card.body ? (
        <BodyText>{card.body}</BodyText>
      ) : null}
      <ActivityStrip card={card} />
    </>
  );
}
