import { apiPath, query } from "../../path";
import { type BaseApiClient, type ApiResponse } from "../../base-client";
import type { MarketPage } from "~/lib/contracts/market-contract";

export type { MarketPage };

export interface MarketPageParams {
  sort?: string;
  category?: string;
  stage?: string;
  search?: string;
  /** The previous page's `nextCursor`; omit for the first page. Opaque: never build or edit one. */
  cursor?: string | null;
  limit?: number;
}

/** The platform-wide token market. The viewer is the signed actor the BFF attaches, never a parameter. */
export class MarketEndpoint {
  constructor(private client: BaseApiClient) {}

  getProjects(params: MarketPageParams = {}): Promise<ApiResponse<MarketPage>> {
    const q = query({
      sort: params.sort,
      category: params.category,
      stage: params.stage,
      search: params.search,
      cursor: params.cursor ?? undefined,
      limit: params.limit,
    });
    return this.client.get<MarketPage>(apiPath`/api/market/projects${q}`);
  }
}
