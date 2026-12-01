import { introductionOf } from "~/lib/feed/card-facts";

import { ActivityStrip } from "./activity-strip";
import { BodyText, BodyTitle } from "./body-parts";
import type { FeedBodyProps } from "./types";

/** "Joined ArdaNova", their headline, and their introduction in full when they wrote one. */
export function MemberBody({ card }: FeedBodyProps) {
  const introduction = introductionOf(card);
  return (
    <>
      <BodyTitle>Joined ArdaNova</BodyTitle>
      {card.bodyIsUserWritten && card.body ? (
        <BodyText>{card.body}</BodyText>
      ) : null}
      {introduction ? (
        <p className="mt-2 text-[15px] leading-relaxed break-words whitespace-pre-wrap">
          {introduction.text}
        </p>
      ) : null}
      <ActivityStrip card={card} omitWithText />
    </>
  );
}
