import { ActivityStrip } from "./activity-strip";
import { BodyText, BodyTitle } from "./body-parts";
import type { FeedBodyProps } from "./types";

/** The guild name; members joining arrive as activity lines. */
export function GuildBody({ card }: FeedBodyProps) {
  const name = card.title?.trim() || card.guild?.name;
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
