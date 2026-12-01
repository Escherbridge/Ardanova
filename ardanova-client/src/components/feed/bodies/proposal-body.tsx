import { Clock, Flag } from "lucide-react";

import { humanizeCode } from "~/lib/taxonomy/labels";

import { ActivityStrip } from "./activity-strip";
import { BodyText, BodyTitle, Fact, FactsRow, shortDate } from "./body-parts";
import type { FeedBodyProps } from "./types";

/** The title, when voting closes and, once decided, how it ended; never a tally. */
export function ProposalBody({ card }: FeedBodyProps) {
  const title = card.title?.trim();
  const closesAt = card.detail?.proposal?.closesAt;
  const closes = closesAt ? shortDate(closesAt) : null;
  const outcome = card.detail?.proposal?.outcome?.trim();
  return (
    <>
      {title ? <BodyTitle>{title}</BodyTitle> : null}
      {card.bodyIsUserWritten && card.body ? (
        <BodyText>{card.body}</BodyText>
      ) : null}
      {closes || outcome ? (
        <FactsRow>
          {closes ? (
            <Fact icon={<Clock />}>
              {outcome ? "Closed" : "Closes"}{" "}
              <time dateTime={closesAt ?? undefined} suppressHydrationWarning>
                {closes}
              </time>
            </Fact>
          ) : null}
          {outcome ? (
            <Fact icon={<Flag />}>Outcome: {humanizeCode(outcome)}</Fact>
          ) : null}
        </FactsRow>
      ) : null}
      <ActivityStrip card={card} />
    </>
  );
}
