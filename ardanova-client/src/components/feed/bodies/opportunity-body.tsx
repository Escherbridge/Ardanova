import { Briefcase, ListChecks, Radio } from "lucide-react";

import { stateBadgeOf } from "~/lib/feed/state-tones";
import { humanizeCode } from "~/lib/taxonomy/labels";

import { ActivityStrip } from "./activity-strip";
import { BodyText, BodyTitle, Fact, FactsRow } from "./body-parts";
import type { FeedBodyProps } from "./types";

/** The job post's title, role and key requirement; the status shows here only when the frame has no badge for it. */
export function OpportunityBody({ card }: FeedBodyProps) {
  const title = card.title?.trim() || card.opportunity?.title;
  const detail = card.detail?.opportunity;
  const role = detail?.role?.trim();
  const requirement = detail?.keyRequirement?.trim();
  const status =
    detail && !stateBadgeOf(card) ? humanizeCode(detail.status) : null;
  return (
    <>
      {title ? <BodyTitle>{title}</BodyTitle> : null}
      {card.bodyIsUserWritten && card.body ? (
        <BodyText>{card.body}</BodyText>
      ) : null}
      {role || requirement || status ? (
        <FactsRow>
          {role ? <Fact icon={<Briefcase />}>{role}</Fact> : null}
          {requirement ? (
            <Fact icon={<ListChecks />}>Needs {requirement}</Fact>
          ) : null}
          {status ? <Fact icon={<Radio />}>{status}</Fact> : null}
        </FactsRow>
      ) : null}
      <ActivityStrip card={card} />
    </>
  );
}
