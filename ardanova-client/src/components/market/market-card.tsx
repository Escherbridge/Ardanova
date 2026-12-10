"use client";

import { useMemo } from "react";
import Link from "next/link";
import { Coins, Gauge, Layers, Radio, Users } from "lucide-react";

import { Fact, FactsRow } from "~/components/feed/bodies/body-parts";
import { FeedCard } from "~/components/feed/feed-card";
import { Button } from "~/components/ui/button";
import type { MarketRow } from "~/lib/contracts/market-contract";
import { marketCard } from "~/lib/feed/list-cards";
import { categoryLabel } from "~/lib/taxonomy/labels";

import {
  UNAVAILABLE,
  describeLatest,
  describeOffer,
  describeQuote,
  describeSupply,
  formatCount,
  formatPercent,
  formatRaise,
  projectHref,
} from "./market-format";
import { MarkSparkline } from "./market-sparkline";

/** One market row as the shared project card: stage badge, funding mark, categories; the honest numbers ride as facts. */
export function MarketCard({ row }: { row: MarketRow }) {
  const { project, token, funding, activity, yourQuote } = row;
  const card = useMemo(
    () =>
      marketCard({
        id: project.id,
        name: project.name,
        slug: project.slug,
        stage: project.stage,
        categories: project.categories.map(categoryLabel),
        fundingPercent: funding.percent,
        lastActivityAt: activity.lastEventAt,
      }),
    [project, funding.percent, activity.lastEventAt],
  );
  const href = projectHref(row);
  const percentUnshown = funding.percent === null || funding.percent <= 0;
  return (
    <FeedCard
      card={card}
      density="compact"
      listing={{
        hideAuthorName: true,
        hideTime: activity.lastEventAt === null,
        titleHref: href,
        action: (
          <Button asChild size="sm" variant="outline">
            <Link href={href} data-primary-action="">
              Open project
            </Link>
          </Button>
        ),
        extra: (
          <>
            <FactsRow>
              <Fact icon={<Layers />}>
                <span className="font-mono">{token.symbol}</span>
              </Fact>
              <Fact icon={<Users />}>
                {formatCount(row.holders)}{" "}
                {row.holders === 1 ? "holder" : "holders"}
              </Fact>
              <Fact icon={<Gauge />}>{describeSupply(token)}</Fact>
              <Fact icon={<Radio />}>{describeLatest(activity)}</Fact>
            </FactsRow>
            <FactsRow>
              {funding.percent === null && row.amountsWithheld ? (
                <Fact icon={<Coins />}>Fewer than 3 holders</Fact>
              ) : (
                <>
                  {percentUnshown ? (
                    <Fact icon={<Coins />}>
                      {formatPercent(funding.percent)}
                    </Fact>
                  ) : null}
                  <Fact icon={<Coins />}>{formatRaise(funding)}</Fact>
                </>
              )}
              {funding.markChange7d !== null && funding.markChange7d > 0 ? (
                <Fact icon={<Gauge />}>
                  +{funding.markChange7d} points in 7 d
                </Fact>
              ) : null}
              {funding.offerPerUnit === null && !yourQuote ? (
                <Fact icon={<Coins />}>{UNAVAILABLE}</Fact>
              ) : null}
              {funding.offerPerUnit !== null ? (
                <Fact icon={<Coins />}>
                  {describeOffer(funding.offerPerUnit)}
                </Fact>
              ) : null}
              {yourQuote ? (
                <Fact icon={<Coins />}>{describeQuote(yourQuote)}</Fact>
              ) : null}
            </FactsRow>
            <MarkSparkline history={funding.markHistory} />
          </>
        ),
      }}
    />
  );
}
