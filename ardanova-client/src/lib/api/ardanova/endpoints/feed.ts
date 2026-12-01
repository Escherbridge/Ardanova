import { apiPath, query } from "../../path";
import { type BaseApiClient, type ApiResponse } from "../../base-client";
import type {
  FeedCard,
  FeedNewSince,
  FeedPage,
  FeedPostTypeCode,
  FeedScope,
  FeedSubjectKind,
  FeedView,
} from "~/lib/contracts/feed-contract";

export type { FeedCard, FeedPage, FeedPostTypeCode, FeedScope };

export interface FeedPageParams {
  /** The previous page's `nextCursor`; omit for the first page. Opaque: never build or edit one. */
  cursor?: string | null;
  limit?: number;
  scope?: FeedScope;
  /** Server-side view; changing it (or `kinds`) means a new cursor. */
  view?: FeedView;
  kinds?: readonly FeedSubjectKind[];
}

export interface FeedNewSinceParams {
  /** ISO 8601 time the visible page was pinned to. */
  asOf: string;
  scope?: FeedScope;
  view?: FeedView;
  kinds?: readonly FeedSubjectKind[];
}

/**
 * The ranked feed. The viewer is the signed actor the BFF attaches (or nobody: PUBLIC only), never a
 * parameter; every page is re-filtered server-side, so a cursor can only skip, never reveal.
 */
export class FeedEndpoint {
  constructor(private client: BaseApiClient) {}

  getPage(params: FeedPageParams = {}): Promise<ApiResponse<FeedPage>> {
    const q = query({
      cursor: params.cursor ?? undefined,
      limit: params.limit,
      scope: params.scope,
      view: params.view,
      kinds: params.kinds?.length ? params.kinds.join(",") : undefined,
    });
    return this.client.get<FeedPage>(apiPath`/api/feed${q}`);
  }

  /** Cards that moved since `asOf`, capped at 99 (`capped` = "99+"). Same read gate as `getPage`. */
  newSince(params: FeedNewSinceParams): Promise<ApiResponse<FeedNewSince>> {
    const q = query({
      asOf: params.asOf,
      scope: params.scope,
      view: params.view,
      kinds: params.kinds?.length ? params.kinds.join(",") : undefined,
    });
    return this.client.get<FeedNewSince>(apiPath`/api/feed/new-since${q}`);
  }
}
