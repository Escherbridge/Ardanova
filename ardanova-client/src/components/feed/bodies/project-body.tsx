import { fundingPercentOf } from "~/lib/feed/card-facts";

import { ActivityStrip } from "./activity-strip";
import { BodyText, BodyTitle, FundingMark } from "./body-parts";
import type { FeedBodyProps } from "./types";

/** Title, the one-line problem, and a funding mark as a percentage (never an amount). */
export function ProjectBody({ card }: FeedBodyProps) {
  const title = card.title?.trim() || card.project?.title;
  const summary = card.project?.summary?.trim();
  const percent = fundingPercentOf(card);
  return (
    <>
      {title ? <BodyTitle>{title}</BodyTitle> : null}
      {summary ? <BodyText className="line-clamp-1">{summary}</BodyText> : null}
      {percent !== null && percent > 0 ? (
        <FundingMark percent={percent} />
      ) : null}
      <ActivityStrip card={card} />
    </>
  );
}
