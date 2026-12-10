import { apiPath, query } from "../../path";
import { type BaseApiClient, type ApiResponse } from "../../base-client";
import type {
  FeedCard,
  FeedNewSince,
  FeedPage,
  FeedPostTypeCode,
  FeedScope,
  FeedSocial,
  FeedView,
} from "~/lib/contracts/feed-contract";

export type { FeedCard, FeedPage, FeedPostTypeCode, FeedScope };

/** Mirrors `ArdaNova.Domain.Models.Enums.FeedSubjectKind` JSON values. */
export type FeedSubjectKind =
  | "NOTE"
  | "PROJECT"
  | "TASK"
  | "OPPORTUNITY"
  | "EVENT"
  | "GUILD"
  | "PROPOSAL"
  | "PRODUCT"
  | "MEMBER";

export type FeedPublishAudience =
  | "PUBLIC"
  | "PROJECT_MEMBERS"
  | "GUILD_MEMBERS"
  | "PRIVATE";

/** `POST /api/feed/items`; the author is the signed actor, never a field. */
export interface FeedPublishParams {
  subjectKind: FeedSubjectKind;
  /** The object's id; omit for a NOTE, and for MEMBER (always you). */
  subjectId?: string;
  /** A note's text, or the words added to the object's card. */
  content?: string;
  /** NOTE only. An object's card always has the object's own audience; the request never picks it. */
  visibility?: FeedPublishAudience;
  /** TASK only: mark the task card as asking for help. */
  ask?: boolean;
  /** NOTE only: attach the note to a project or guild you belong to. */
  projectId?: string;
  guildId?: string;
  /** NOTE only: up to six images of the author's own under `posts/`; the API checks every key. */
  media?: { bucketPath: string; alt?: string }[];
}

export type FeedPublishOutcome =
  | "Created"
  | "Restored"
  | "Updated"
  | "Unchanged";

/** `GET /api/feed/intro`: true only for a member with no post, no introduction and no dismissal. */
export interface FeedIntro {
  show: boolean;
}

export interface FeedPublishResult {
  cardId: string;
  outcome: FeedPublishOutcome;
  subjectKind: FeedSubjectKind;
  subjectId?: string | null;
  /** The audience the card actually has (never wider than the object's own). */
  audience: FeedPublishAudience;
}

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

  /** Whether Home should offer "Introduce yourself" to the signed member. */
  intro(): Promise<ApiResponse<FeedIntro>> {
    return this.client.get<FeedIntro>("/api/feed/intro");
  }

  /** Dismisses the prompt for good (idempotent). */
  dismissIntro(): Promise<ApiResponse<FeedIntro>> {
    return this.client.post<FeedIntro>("/api/feed/intro/dismiss", {});
  }

  /** Clears your own words from your shares on a card (never anyone else's); 404 when you have none. */
  withdrawWords(cardId: string): Promise<ApiResponse<{ withdrawn: number }>> {
    return this.client.delete<{ withdrawn: number }>(
      apiPath`/api/feed/items/${cardId}/words`,
    );
  }

  /** One mutation for a note, an object's single card or a member's introduction. */
  publish(params: FeedPublishParams): Promise<ApiResponse<FeedPublishResult>> {
    return this.client.post<FeedPublishResult>("/api/feed/items", params);
  }

  /** The feed post behind each listed object (at most 50 ids of one kind) with its counters, follow and activity. */
  social(
    kind: FeedSubjectKind,
    ids: readonly string[],
    clientIp?: string | null,
  ): Promise<ApiResponse<{ items: FeedSocial[] }>> {
    const q = query({ kind, ids: ids.join(",") });
    return this.client.get<{ items: FeedSocial[] }>(
      apiPath`/api/feed/social${q}`,
      // Anonymous readers are rate-limited per address; only the BFF may name it.
      clientIp ? { "X-Forwarded-Client-Ip": clientIp } : undefined,
    );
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
