import { ActivityStrip } from "./activity-strip";
import { BodyText, BodyTitle } from "./body-parts";
import type { FeedBodyProps } from "./types";

const countOf = (count: number, noun: string) =>
  `${count} ${noun}${count === 1 ? "" : "s"}`;

/** The guild name once, its one-line description and "N members · M projects"; members joining arrive as activity lines. */
export function GuildBody({ card }: FeedBodyProps) {
  const name = card.title?.trim() || card.guild?.name;
  const detail = card.detail?.guild;
  const description = card.bodyIsUserWritten
    ? card.body
    : detail?.description?.trim();
  return (
    <>
      {name ? <BodyTitle>{name}</BodyTitle> : null}
      {description ? <BodyText>{description}</BodyText> : null}
      {detail ? (
        <p className="text-muted-foreground mt-2 text-sm">
          {countOf(detail.memberCount, "member")} ·{" "}
          {countOf(detail.projectCount, "project")}
        </p>
      ) : null}
      <ActivityStrip card={card} />
    </>
  );
}
