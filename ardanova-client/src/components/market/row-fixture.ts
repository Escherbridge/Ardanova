import type { MarketPage, MarketRow } from "~/lib/contracts/market-contract";

interface RowOverrides {
  project?: Partial<MarketRow["project"]>;
  token?: Partial<MarketRow["token"]>;
  funding?: Partial<MarketRow["funding"]>;
  holders?: number;
  activity?: Partial<MarketRow["activity"]>;
  yourQuote?: MarketRow["yourQuote"];
  amountsWithheld?: boolean;
  trading?: Partial<MarketRow["trading"]>;
}

/** A .NET MarketRowDto as the API serializes it: a funded token with history, no quote, no trades. Test-only. */
export function marketRowFixture(overrides: RowOverrides = {}): MarketRow {
  return {
    project: {
      id: "project-barn",
      name: "Barn raising",
      slug: "barn-raising",
      categories: ["CONSTRUCTION"],
      stage: "PUBLISHED",
      ...overrides.project,
    },
    token: {
      symbol: "BARN",
      name: "Barn units",
      status: "ACTIVE",
      gate: "FUNDING",
      totalSupply: 1000,
      allocated: 600,
      remaining: 350,
      ...overrides.token,
    },
    funding: {
      raised: 5000,
      target: 10000,
      percent: 50,
      lastMark: 50,
      lastMarkAt: "2026-11-28T09:00:00Z",
      markChange7d: 25,
      offerPerUnit: 20,
      markHistory: [
        { mark: 25, at: "2026-11-10T09:00:00Z" },
        { mark: 50, at: "2026-11-28T09:00:00Z" },
      ],
      ...overrides.funding,
    },
    holders: overrides.holders ?? 3,
    activity: {
      lastEventType: "MILESTONE",
      lastEventAt: "2026-11-30T09:00:00Z",
      events24h: 1,
      events7d: 3,
      ...overrides.activity,
    },
    yourQuote: overrides.yourQuote ?? null,
    trading: {
      lastPrice: null,
      volume24h: null,
      priceChange24h: null,
      ...overrides.trading,
    },
    amountsWithheld: overrides.amountsWithheld ?? false,
  };
}

export function marketPageFixture(
  items: MarketRow[],
  nextCursor: string | null = null,
): MarketPage {
  return { items, nextCursor };
}
