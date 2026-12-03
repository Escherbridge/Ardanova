import { z } from "zod";
import { TRPCError } from "@trpc/server";
import {
  createTRPCRouter,
  protectedProcedure,
  publicProcedure,
} from "~/server/api/trpc";
import { runWithActorAssertion } from "~/server/actor-assertion";
import { errorWithRetryAfter } from "~/server/api/retry-after-error";
import { apiClient } from "~/lib/api";
import { trustedClientIp } from "~/lib/media-rate-limit";
import {
  POST_MEDIA_MAX_ITEMS,
  postMediaItemSchema,
} from "~/lib/contracts/media-upload";
import {
  FEED_SUBJECT_KINDS,
  feedNewSinceSchema,
  feedPageSchema,
  FEED_SOCIAL_MAX_IDS,
  feedScopeSchema,
  feedSocialPageSchema,
  feedViewSchema,
} from "~/lib/contracts/feed-contract";

/**
 * The ranked feed: a thin proxy over GET /api/feed. Ranking, visibility and paging are the API's; this
 * router only attaches the reader as the signed actor (signed out: PUBLIC only) and checks the contract.
 * Shaped for `useInfiniteQuery`: input `{ cursor?, limit, scope? }`, output `{ items, nextCursor }`.
 */

type FeedReader = { id?: string | null; role?: string } | null | undefined;

async function readAsViewer<T>(
  reader: FeedReader,
  call: () => Promise<T>,
): Promise<T> {
  if (!reader?.id) return call();
  return runWithActorAssertion({ subject: reader.id, role: reader.role }, call);
}

/** tRPC codes for a publish refusal; 404 also answers an object the caller cannot see. */
const PUBLISH_STATUS_CODES: Partial<Record<number, TRPCError["code"]>> = {
  400: "BAD_REQUEST",
  401: "UNAUTHORIZED",
  403: "FORBIDDEN",
  404: "NOT_FOUND",
  422: "UNPROCESSABLE_CONTENT",
  429: "TOO_MANY_REQUESTS",
};

export const feedRouter = createTRPCRouter({
  // ---- read (ranker and paging lane): getPage, newSince ----
  getPage: publicProcedure
    .input(
      z.object({
        cursor: z.string().min(1).max(4096).nullish(),
        limit: z.number().int().min(1).max(50).default(20),
        scope: feedScopeSchema.optional(),
        /** Server-side cut; changing it (or `kinds`) means starting over without a cursor. */
        view: feedViewSchema.optional(),
        kinds: z
          .array(z.enum(FEED_SUBJECT_KINDS))
          .max(FEED_SUBJECT_KINDS.length)
          .optional(),
      }),
    )
    .query(async ({ input, ctx }) => {
      const response = await readAsViewer(ctx.session?.user, () =>
        apiClient.feed.getPage({
          cursor: input.cursor ?? undefined,
          limit: input.limit,
          scope: input.scope,
          view: input.view,
          kinds: input.kinds,
        }),
      );

      if (response.error || !response.data) {
        // A project this reader may not see 404s exactly like a missing one; a stale or foreign cursor 400s.
        throw new TRPCError({
          code:
            response.status === 404
              ? "NOT_FOUND"
              : response.status === 400
                ? "BAD_REQUEST"
                : "INTERNAL_SERVER_ERROR",
          message: response.error ?? "Failed to load the feed",
        });
      }

      const page = feedPageSchema.safeParse(response.data);
      if (!page.success) {
        throw new TRPCError({
          code: "BAD_GATEWAY",
          message: "Feed response did not match the feed API contract",
        });
      }
      return page.data;
    }),

  // ---- publish (S3): the one write path; the API derives the author and the audience ----

  publish: protectedProcedure
    .input(
      z.object({
        subjectKind: z.enum([
          "NOTE",
          "PROJECT",
          "TASK",
          "OPPORTUNITY",
          "EVENT",
          "GUILD",
          "PROPOSAL",
          "PRODUCT",
          "MEMBER",
        ]),
        subjectId: z.string().min(1).optional(),
        // A note is capped by the server (PostService.MaxContentLength); mirrored here for a clear client error.
        content: z.string().max(5000).optional(),
        visibility: z
          .enum(["PUBLIC", "PROJECT_MEMBERS", "GUILD_MEMBERS", "PRIVATE"])
          .optional(),
        ask: z.boolean().optional(),
        projectId: z.string().min(1).optional(),
        guildId: z.string().min(1).optional(),
        media: z
          .array(postMediaItemSchema)
          .max(POST_MEDIA_MAX_ITEMS)
          .optional(),
      }),
    )
    .mutation(async ({ input }) => {
      const response = await apiClient.feed.publish(input);
      if (response.error || !response.data) {
        throw errorWithRetryAfter(
          PUBLISH_STATUS_CODES[response.status] ?? "INTERNAL_SERVER_ERROR",
          response.error ?? "Failed to publish to the feed",
          response.retryAfterSeconds,
        );
      }
      return response.data;
    }),

  withdrawWords: protectedProcedure
    .input(z.object({ cardId: z.string().min(1).max(100) }))
    .mutation(async ({ input }) => {
      const response = await apiClient.feed.withdrawWords(input.cardId);
      if (response.error || !response.data) {
        throw new TRPCError({
          code:
            PUBLISH_STATUS_CODES[response.status] ?? "INTERNAL_SERVER_ERROR",
          message: response.error ?? "Failed to withdraw your words",
        });
      }
      return response.data;
    }),

  // ---- intro prompt (S3): whether Home offers "Introduce yourself" ----

  intro: protectedProcedure.query(async () => {
    const response = await apiClient.feed.intro();
    if (response.error || !response.data) {
      throw new TRPCError({
        code: PUBLISH_STATUS_CODES[response.status] ?? "INTERNAL_SERVER_ERROR",
        message: response.error ?? "Failed to read the intro prompt",
      });
    }
    return response.data;
  }),

  dismissIntro: protectedProcedure.mutation(async () => {
    const response = await apiClient.feed.dismissIntro();
    if (response.error || !response.data) {
      throw new TRPCError({
        code: PUBLISH_STATUS_CODES[response.status] ?? "INTERNAL_SERVER_ERROR",
        message: response.error ?? "Failed to dismiss the intro prompt",
      });
    }
    return response.data;
  }),

  /** The feed post and social facts behind one list page's objects: one batched read, same read gate as getPage. */
  social: publicProcedure
    .input(
      z.object({
        kind: z.enum(FEED_SUBJECT_KINDS),
        ids: z
          .array(z.string().regex(/^[A-Za-z0-9_-]{1,100}$/))
          .max(FEED_SOCIAL_MAX_IDS),
      }),
    )
    .query(async ({ input, ctx }) => {
      if (input.ids.length === 0) return { items: [] };
      const response = await readAsViewer(ctx.session?.user, () =>
        apiClient.feed.social(
          input.kind,
          input.ids,
          trustedClientIp(ctx.headers),
        ),
      );

      if (response.error || !response.data) {
        throw new TRPCError({
          code:
            response.status === 400 ? "BAD_REQUEST" : "INTERNAL_SERVER_ERROR",
          message: response.error ?? "Failed to load the feed posts",
        });
      }

      const page = feedSocialPageSchema.safeParse(response.data);
      if (!page.success) {
        throw new TRPCError({
          code: "BAD_GATEWAY",
          message: "Feed response did not match the feed API contract",
        });
      }
      return page.data;
    }),

  /** How many cards moved since the page was pinned (the "N updated" pill); same gate as getPage. */
  newSince: publicProcedure
    .input(
      z.object({
        /** The `asOf` the visible page was pinned to: an ISO 8601 time (e.g. when its first page was fetched). */
        asOf: z.string().datetime({ offset: true }),
        scope: feedScopeSchema.optional(),
        view: feedViewSchema.optional(),
        kinds: z
          .array(z.enum(FEED_SUBJECT_KINDS))
          .max(FEED_SUBJECT_KINDS.length)
          .optional(),
      }),
    )
    .query(async ({ input, ctx }) => {
      const response = await readAsViewer(ctx.session?.user, () =>
        apiClient.feed.newSince(input),
      );

      if (response.error || !response.data) {
        throw new TRPCError({
          code:
            response.status === 404
              ? "NOT_FOUND"
              : response.status === 400
                ? "BAD_REQUEST"
                : "INTERNAL_SERVER_ERROR",
          message: response.error ?? "Failed to count feed updates",
        });
      }

      const parsed = feedNewSinceSchema.safeParse(response.data);
      if (!parsed.success) {
        throw new TRPCError({
          code: "BAD_GATEWAY",
          message: "Feed response did not match the feed API contract",
        });
      }
      return parsed.data;
    }),
});
