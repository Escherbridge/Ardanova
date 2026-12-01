import { Coins, Tag } from "lucide-react";

import { categoryLabel } from "~/lib/taxonomy/labels";

import { ActivityStrip } from "./activity-strip";
import { BodyText, BodyTitle, Fact, FactsRow } from "./body-parts";
import type { FeedBodyProps } from "./types";

/** The product name with its price label and category (the card's detail). */
export function ProductBody({ card }: FeedBodyProps) {
  const name = card.title?.trim();
  const price = card.detail?.product?.priceLabel.trim();
  const category = card.detail?.product?.category?.trim();
  return (
    <>
      {name ? <BodyTitle>{name}</BodyTitle> : null}
      {card.bodyIsUserWritten && card.body ? (
        <BodyText>{card.body}</BodyText>
      ) : null}
      {price || category ? (
        <FactsRow>
          {price ? <Fact icon={<Coins />}>{price}</Fact> : null}
          {category ? (
            <Fact icon={<Tag />}>{categoryLabel(category)}</Fact>
          ) : null}
        </FactsRow>
      ) : null}
      <ActivityStrip card={card} />
    </>
  );
}
