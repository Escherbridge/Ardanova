import { Coins, LifeBuoy, UserRound } from "lucide-react";

import { activityAge, activityLinesOf, isHelpAsk } from "~/lib/feed/card-facts";

import { ActivityStrip } from "./activity-strip";
import { BodyText, BodyTitle, Fact, FactsRow } from "./body-parts";
import type { FeedBodyProps } from "./types";

const HELP_REQUESTED = "HELP_REQUESTED";

/** Title, assignee, paid marker and the help ask; the state itself is the frame's one badge. */
export function TaskBody({ card }: FeedBodyProps) {
  const assignee =
    card.task?.assigneeName?.trim() ||
    (card.state && /^(CLAIMED|IN_REVIEW)$/i.test(card.state.code)
      ? card.state.actorName?.trim()
      : null);
  const paid = card.task?.paid === true;
  const asking = isHelpAsk(card);
  const askLine = activityLinesOf(card, { onlyKinds: [HELP_REQUESTED] })[0];
  const title = card.title?.trim();

  return (
    <>
      {title ? <BodyTitle>{title}</BodyTitle> : null}
      {card.bodyIsUserWritten && card.body ? (
        <BodyText className="whitespace-pre-wrap">{card.body}</BodyText>
      ) : null}
      {assignee || paid || asking ? (
        <FactsRow>
          {assignee ? (
            <Fact icon={<UserRound />}>Assigned to {assignee}</Fact>
          ) : null}
          {paid ? <Fact icon={<Coins />}>Paid</Fact> : null}
          {asking ? (
            <Fact icon={<LifeBuoy />}>
              {askLine ? (
                <>
                  {askLine.text} ·{" "}
                  <time dateTime={askLine.occurredAt} suppressHydrationWarning>
                    {activityAge(askLine.occurredAt)}
                  </time>
                </>
              ) : (
                "Asking for help"
              )}
            </Fact>
          ) : null}
        </FactsRow>
      ) : null}
      <ActivityStrip card={card} omitKinds={[HELP_REQUESTED]} />
    </>
  );
}
