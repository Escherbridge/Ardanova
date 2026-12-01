"use client";

import type { MarketQuery } from "~/lib/contracts/market-contract";
import { api } from "~/trpc/react";

export const MARKET_PAGE_SIZE = 25;

/** What Home asks for before anyone filters; the switch prefetches exactly this. */
export const DEFAULT_MARKET_QUERY: MarketQuery = { sort: "activity" };

/** The one tRPC input for a view state, so the table, the rail and the prefetch share a cache entry. */
export function marketInput(query: MarketQuery) {
  return {
    limit: MARKET_PAGE_SIZE,
    sort: query.sort,
    category: query.category || undefined,
    stage: query.stage || undefined,
    search: query.search?.trim() || undefined,
  };
}

/** Keyset pages of the market; the previous result stays on screen while a new filter loads. */
export function useMarketPages(query: MarketQuery) {
  return api.market.getPage.useInfiniteQuery(marketInput(query), {
    getNextPageParam: (page) => page.nextCursor ?? undefined,
    placeholderData: (previous) => previous,
  });
}
