import { Sprout } from "lucide-react";

import { fundingPercentOf } from "~/lib/feed/card-facts";
import { humanizeCode } from "~/lib/taxonomy/labels";

import { ActivityStrip } from "./activity-strip";
import { BodyText, BodyTitle, Fact, FactsRow, FundingMark } from "./body-parts";
import type { FeedBodyProps } from "./types";

/** Title, the one-line problem, its stage, and a funding mark as a percentage (never an amount). */
export function ProjectBody({ card }: FeedBodyProps) {
  const title = card.title?.trim() || card.project?.title;
  const problem =
    card.detail?.project?.problem.trim() || card.project?.summary?.trim();
  const stage = card.detail?.project?.stage
    ? humanizeCode(card.detail.project.stage)
    : null;
  const percent = fundingPercentOf(card);
  return (
    <>
      {title ? <BodyTitle>{title}</BodyTitle> : null}
      {problem ? <BodyText className="line-clamp-2">{problem}</BodyText> : null}
      {stage ? (
        <FactsRow>
          <Fact icon={<Sprout />}>{stage}</Fact>
        </FactsRow>
      ) : null}
      {percent !== null && percent > 0 ? (
        <FundingMark percent={percent} />
      ) : null}
      <ActivityStrip card={card} />
    </>
  );
}
