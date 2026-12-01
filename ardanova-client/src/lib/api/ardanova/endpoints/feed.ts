import { apiPath, query } from "../../path";
import { type BaseApiClient, type ApiResponse } from "../../base-client";
import type {
  FeedCard,
  FeedPage,
  FeedPostTypeCode,
  FeedScope,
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
}
