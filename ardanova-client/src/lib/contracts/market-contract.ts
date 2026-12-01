import { z } from "zod";

/** The sorts the market API accepts; also the order the sort control offers them in. */
export const MARKET_SORTS = [
  "activity",
  "funding",
  "holders",
  "newest",
] as const;
export type MarketSort = (typeof MARKET_SORTS)[number];

const dotNetDateTimeSchema = z.string().datetime({ offset: true, local: true });

/** A .NET MarketRowDto. Stage and status codes read tolerantly: a newer API may add values. */
export const marketRowSchema = z.object({
  project: z.object({
    id: z.string().min(1),
    name: z.string(),
    slug: z.string().min(1),
    categories: z.array(z.string()),
    stage: z.string().min(1),
  }),
  token: z.object({
    symbol: z.string(),
    name: z.string(),
    status: z.string(),
    gate: z.string(),
    totalSupply: z.number().int(),
    /** Null while amounts are withheld (fewer than 3 holders). */
    allocated: z.number().int().nullable(),
    remaining: z.number().int().nullable(),
  }),
  funding: z.object({
    raised: z.number().nullable(),
    target: z.number().nullable(),
    percent: z.number().nullable(),
    lastMark: z.number().int().nullable(),
    lastMarkAt: dotNetDateTimeSchema.nullable(),
    markChange7d: z.number().int().nullable(),
    /** Declared primary-raise price in US dollars; a project setting, not a trade. */
    offerPerUnit: z.number().nullable(),
    markHistory: z.array(
      z.object({ mark: z.number().int(), at: dotNetDateTimeSchema }),
    ),
  }),
  /** A count; the API never sends who holds. */
  holders: z.number().int(),
  activity: z.object({
    lastEventType: z.string().nullable(),
    lastEventAt: dotNetDateTimeSchema.nullable(),
    events24h: z.number().int(),
    events7d: z.number().int(),
  }),
  /** The VIEWER'S OWN latest sale-back quote per unit; the API never sends anyone else's. */
  yourQuote: z
    .object({
      currencyCode: z.string(),
      perUnit: z.number(),
      quotedAt: dotNetDateTimeSchema,
      expiresAt: dotNetDateTimeSchema,
    })
    .nullable(),
  /** Always null until the platform has settled trades. */
  trading: z.object({
    lastPrice: z.number().nullable(),
    volume24h: z.number().nullable(),
    priceChange24h: z.number().nullable(),
  }),
  /** Fewer than 3 holders: the count is shown, amounts derived from their units are not. */
  amountsWithheld: z.boolean(),
});

export const marketPageSchema = z.object({
  items: z.array(marketRowSchema),
  nextCursor: z.string().nullable(),
});

export type MarketRow = z.infer<typeof marketRowSchema>;
export type MarketPage = z.infer<typeof marketPageSchema>;

/** What the market view asks for. Empty strings are "no filter". */
export interface MarketQuery {
  sort: MarketSort;
  category?: string;
  stage?: string;
  search?: string;
}

/** The economy the platform reports, as the market view labels it. */
export const marketEconomySchema = z.enum([
  "simulated",
  "testnet",
  "live",
  "unknown",
]);
export type MarketEconomy = z.infer<typeof marketEconomySchema>;
