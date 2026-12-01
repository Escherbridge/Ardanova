import { z } from "zod";
import { TRPCError } from "@trpc/server";
import { createTRPCRouter, publicProcedure } from "~/server/api/trpc";
import { apiClient } from "~/lib/api";
import {
  MARKET_SORTS,
  marketPageSchema,
  type MarketEconomy,
} from "~/lib/contracts/market-contract";

/**
 * The token market: a thin proxy over GET /api/market/projects. Visibility, sorting and paging are the API's;
 * this router attaches the reader as the signed actor (signed out: public projects only) and checks the contract.
 * Shaped for `useInfiniteQuery`: input `{ cursor?, limit, sort, category?, stage?, search? }`.
 */

/** The backend's anonymous /health `economy` field; anything unreadable is "unknown". */
async function readEconomy(): Promise<MarketEconomy> {
  const apiUrl = process.env.API_URL;
  if (!apiUrl) return "unknown";
  const controller = new AbortController();
  const timeoutId = setTimeout(() => controller.abort(), 1_500);
  try {
    const response = await fetch(new URL("/health", apiUrl), {
      headers: { Accept: "application/json" },
      cache: "no-store",
      signal: controller.signal,
    });
    if (!response.ok) return "unknown";
    const body = (await response.json()) as { economy?: unknown };
    return body.economy === "simulated" ||
      body.economy === "testnet" ||
      body.economy === "live"
      ? body.economy
      : "unknown";
  } catch {
    return "unknown";
  } finally {
    clearTimeout(timeoutId);
  }
}

export const marketRouter = createTRPCRouter({
  getPage: publicProcedure
    .input(
      z.object({
        cursor: z.string().min(1).max(512).nullish(),
        limit: z.number().int().min(1).max(50).default(25),
        sort: z.enum(MARKET_SORTS).default("activity"),
        category: z.string().trim().max(64).optional(),
        stage: z.string().trim().max(32).optional(),
        search: z.string().trim().max(100).optional(),
      }),
    )
    .query(async ({ input }) => {
      // publicProcedure signs the read as the session user (none: public projects only).
      const response = await apiClient.market.getProjects({
        cursor: input.cursor ?? undefined,
        limit: input.limit,
        sort: input.sort,
        category: input.category || undefined,
        stage: input.stage || undefined,
        search: input.search || undefined,
      });

      if (response.error || !response.data) {
        // A stale or foreign cursor 400s; everything else is a service failure the view retries.
        throw new TRPCError({
          code:
            response.status === 400 ? "BAD_REQUEST" : "INTERNAL_SERVER_ERROR",
          message: response.error ?? "Failed to load the market",
        });
      }

      const page = marketPageSchema.safeParse(response.data);
      if (!page.success) {
        throw new TRPCError({
          code: "BAD_GATEWAY",
          message: "Market response did not match the market API contract",
        });
      }
      return page.data;
    }),

  /** Which economy the platform is running, so the view can say "practice" or "test network" beside the numbers. */
  economy: publicProcedure.query(async () => ({ mode: await readEconomy() })),
});
