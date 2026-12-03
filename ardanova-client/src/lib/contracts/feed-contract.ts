import { z } from "zod";

/** PostType values this client knows; the API adds envelope kinds over time (see `feedPostTypeCodeSchema`). */
export const FEED_POST_TYPES = [
  "POST",
  "PROJECT_UPDATE",
  "GUILD_ACTIVITY",
  "TASK_COMPLETED",
  "MILESTONE",
  "PROPOSAL",
  "SHOP_ITEM",
  "PROJECT_LAUNCHED",
  "FUNDING_PROGRESS",
  "OPPORTUNITY_OPENED",
  "OPPORTUNITY_UPDATE",
  "GUILD_FOUNDED",
  "GUILD_UPDATE",
  "EVENT_SCHEDULED",
  "DISCUSSION",
  "MEMBER_JOINED",
  "HELP_WANTED",
] as const;

/** FeedReasonKind values this client knows; render unknown ones by their `text`. */
export const FEED_REASON_KINDS = [
  "FollowedProject",
  "ProjectTeam",
  "FollowedGuild",
  "GuildMember",
  "FollowedPerson",
  "YourActivity",
  "TagInterest",
  "YourSector",
  "NewInSector",
  "NewProject",
  "Discovery",
  "InScope",
  "StateChanged",
] as const;

export type FeedPostType = (typeof FEED_POST_TYPES)[number];
/** A card's PostType as read from the API: a known value, or one a newer API added since. */
export type FeedPostTypeCode = FeedPostType | (string & {});
/** Read-side PostType: any non-empty code. See src/lib/AGENTS.md §Tolerant enum reads. */
export const feedPostTypeCodeSchema: z.ZodType<FeedPostTypeCode> = z
  .string()
  .min(1);

export type FeedReasonKind = (typeof FEED_REASON_KINDS)[number];
export type FeedReasonKindCode = FeedReasonKind | (string & {});
export const feedReasonKindCodeSchema: z.ZodType<FeedReasonKindCode> = z
  .string()
  .min(1);

/**
 * What a card is about (.NET FeedSubjectKind). A card the API has not given a subject yet reads as NOTE, and a kind a
 * newer API adds reads as NOTE too (the generic card), never as a parse failure.
 */
export const FEED_SUBJECT_KINDS = [
  "NOTE",
  "PROJECT",
  "TASK",
  "OPPORTUNITY",
  "EVENT",
  "GUILD",
  "PROPOSAL",
  "PRODUCT",
  "MEMBER",
] as const;
export type FeedSubjectKind = (typeof FEED_SUBJECT_KINDS)[number];
export const feedSubjectKindSchema = z.enum(FEED_SUBJECT_KINDS).catch("NOTE");

/** Server-side feed views (`view` on the read); an unknown one reads as "all" server-side. */
export const FEED_VIEWS = ["all", "needs-you", "following", "mine"] as const;
export type FeedView = (typeof FEED_VIEWS)[number];
export const feedViewSchema = z.enum(FEED_VIEWS);

/** `priority` of a card: raised while a significant state change is inside the boost window. */
export const FEED_PRIORITIES = ["normal", "raised"] as const;
export type FeedPriority = (typeof FEED_PRIORITIES)[number];

const dotNetDateTimeSchema = z.string().datetime({ offset: true, local: true });

/** A HELP_WANTED card's task states (.NET FeedTaskState); unknown ones read as neither open nor done. */
export const FEED_TASK_STATES = ["OPEN", "PICKED_UP", "DONE"] as const;
export type FeedTaskState = (typeof FEED_TASK_STATES)[number];
export type FeedTaskStateCode = FeedTaskState | (string & {});
export const feedTaskStateCodeSchema: z.ZodType<FeedTaskStateCode> = z
  .string()
  .min(1);

/**
 * The task a HELP_WANTED card asks for (.NET FeedTaskDto); the feed kit's `FeedTaskFacts` is this type.
 * `assigneeName` and `paid` are optional on read so an older API's card still parses; the API always sends both.
 */
export const feedTaskSchema = z.object({
  id: z.string().min(1),
  state: feedTaskStateCodeSchema,
  assigneeName: z.string().nullish(),
  /** Who asked for help (a folded ask); only when their profile is visible to this reader. */
  askedBy: z.object({ id: z.string().min(1), name: z.string() }).nullish(),
  /** equityReward > 0: the task page makes the one readiness read, so `viewer.canClaim` is false. */
  paid: z.boolean().optional(),
});

/**
 * Per-kind facts the object's own page shows publicly, keyed by the card's subject kind. Every key is optional and the
 * whole object may be null or absent; never a vote tally, a per-member amount or a private field.
 */
export const feedDetailSchema = z.object({
  product: z
    .object({ priceLabel: z.string(), category: z.string().nullish() })
    .nullish(),
  proposal: z
    .object({
      closesAt: dotNetDateTimeSchema.nullish(),
      /** PASSED, REJECTED, EXECUTED or EXPIRED once decided; null while open. */
      outcome: z.string().nullish(),
    })
    .nullish(),
  opportunity: z
    .object({
      role: z.string().nullish(),
      keyRequirement: z.string().nullish(),
      status: z.string(),
    })
    .nullish(),
  event: z
    .object({
      startsAt: dotNetDateTimeSchema,
      endsAt: dotNetDateTimeSchema,
      location: z.string().nullish(),
    })
    .nullish(),
  member: z.object({ headline: z.string().nullish() }).nullish(),
  project: z.object({ problem: z.string(), stage: z.string() }).nullish(),
  guild: z
    .object({
      /** First line of the guild's description, already clamped; null when it has none. */
      description: z.string().nullish(),
      memberCount: z.number().int().nonnegative(),
      projectCount: z.number().int().nonnegative(),
    })
    .nullish(),
});

/** A hashtag the Tag table knows; slugs it does not know are absent from a card's `tags`. */
export const feedTagSchema = z.object({
  slug: z.string().min(1),
  label: z.string(),
  kind: z.string(),
});

/** The feed scopes the API accepts; the tag is normalised server-side ("#Carpentry" -> "carpentry"). */
export type FeedScope =
  | "home"
  | `project:${string}`
  | `guild:${string}`
  | `tag:${string}`;

export const feedScopeSchema: z.ZodType<FeedScope> = z
  .string()
  .regex(/^(home|(project|guild|tag):.+)$/) as z.ZodType<FeedScope>;

export const feedReasonSchema = z.object({
  kind: feedReasonKindCodeSchema,
  text: z.string(),
  about: z.string().nullable(),
  aboutId: z.string().nullable(),
});

/** A .NET FeedCardDto. Unknown `postType`/`sourceType`/reason kinds and extra fields parse rather than fail. */
export const feedCardSchema = z.object({
  id: z.string().min(1),
  postType: feedPostTypeCodeSchema,
  sourceType: z.string().nullable(),
  occurredAt: dotNetDateTimeSchema,
  author: z.object({
    id: z.string().min(1),
    name: z.string().nullable(),
    image: z.string().nullable(),
  }),
  title: z.string().nullable(),
  body: z.string(),
  bodyIsUserWritten: z.boolean(),
  hashtags: z.array(z.string()),
  project: z
    .object({
      id: z.string(),
      title: z.string(),
      slug: z.string(),
      summary: z.string().nullable(),
      sectors: z.array(z.string()),
    })
    .nullable(),
  guild: z
    .object({ id: z.string(), name: z.string(), slug: z.string() })
    .nullable(),
  /** The opportunity page resolves by `slug`; optional on read so an older API's id-only link still parses. */
  opportunity: z
    .object({ id: z.string(), title: z.string(), slug: z.string().nullish() })
    .nullable(),
  event: z
    .object({
      id: z.string(),
      title: z.string(),
      startsAt: dotNetDateTimeSchema,
    })
    .nullable(),
  /** Aggregate progress only: the API never sends an amount or a backer. */
  funding: z.object({ percent: z.number().int() }).nullable(),
  thread: z
    .object({
      source: z.string(),
      commentId: z.string(),
      targetType: z.string().nullable(),
      targetId: z.string().nullable(),
      opportunityId: z.string().nullable(),
    })
    .nullable(),
  counters: z.object({
    likes: z.number().int(),
    replies: z.number().int(),
    shares: z.number().int(),
  }),
  /** The reader's standing, computed server-side: pick the primary action from this, never from reason text.
   * `canClaim`: a HELP_WANTED task this reader may pick up in one tap (.NET TaskClaimRule, the claim write's rule). */
  viewer: z.object({
    isMember: z.boolean(),
    isFollowing: z.boolean(),
    canClaim: z.boolean(),
  }),
  isDiscovery: z.boolean(),
  reasons: z.array(feedReasonSchema),
  /** HELP_WANTED cards only; null or absent on every other card. */
  task: feedTaskSchema.nullish(),
  /** A note's images: public `posts/` keys only (the API drops any other). Read through `/api/media`. */
  media: z
    .array(
      z.object({ bucketPath: z.string().min(1), alt: z.string().nullish() }),
    )
    .nullish(),
  /**
   * Unified-feed fields (all optional on read: an older API omits them, and a reader treats absence as
   * "a note, no state, no activity, normal priority").
   */
  /** What the card is about; an unknown kind reads as NOTE. */
  subject: z
    .object({ kind: feedSubjectKindSchema, id: z.string().min(1) })
    .nullish(),
  /** The object's state, sent only when this reader may read the object. `actorName` only if their profile is visible. */
  state: z
    .object({
      code: z.string().min(1),
      label: z.string(),
      changedAt: dotNetDateTimeSchema,
      actorName: z.string().nullish(),
    })
    .nullish(),
  /** Event count and the latest three, newest first; empty when this reader may not read the object. */
  activity: z
    .object({
      count: z.number().int().min(0),
      latest: z.array(
        z.object({
          kind: z.string(),
          state: z.string().nullish(),
          actorName: z.string().nullish(),
          occurredAt: dotNetDateTimeSchema,
          text: z.string().nullish(),
        }),
      ),
    })
    .nullish(),
  /** Per-kind public facts of the object; null or absent when none. */
  detail: feedDetailSchema.nullish(),
  /** Labels for the `hashtags` the Tag table knows (unknown slugs absent); absent from an older API. */
  tags: z.array(feedTagSchema).nullish(),
  /** "raised" while a significant transition is inside the boost window; anything else reads as "normal". */
  priority: z.enum(FEED_PRIORITIES).catch("normal").optional(),
});

export const feedPageSchema = z.object({
  items: z.array(feedCardSchema),
  nextCursor: z.string().nullable(),
  /** The instant this scroll is pinned to; pass it to `feed.newSince`. Absent from an older API. */
  asOf: dotNetDateTimeSchema.nullish(),
});

/** GET /api/feed/new-since: cards that moved since the page was pinned; `capped` means "99+". */
export const feedNewSinceSchema = z.object({
  count: z.number().int().min(0),
  capped: z.boolean(),
});

/** The most object ids one `feed.social` call takes; the API refuses more. */
export const FEED_SOCIAL_MAX_IDS = 50;

/** GET /api/feed/social: a listed object's feed post and the social facts its card shows (see components/feed/AGENTS.md list rows). */
export const feedSocialSchema = z.object({
  subjectKind: feedSubjectKindSchema,
  subjectId: z.string().min(1),
  /** The post a like, reply or follow acts on. */
  postId: z.string().min(1),
  counters: feedCardSchema.shape.counters,
  viewer: feedCardSchema.shape.viewer,
  activity: feedCardSchema.shape.activity,
  project: feedCardSchema.shape.project,
  guild: feedCardSchema.shape.guild,
});

export const feedSocialPageSchema = z.object({
  items: z.array(feedSocialSchema),
});

export type FeedSocial = z.infer<typeof feedSocialSchema>;
export type FeedNewSince = z.infer<typeof feedNewSinceSchema>;
export type FeedDetail = z.infer<typeof feedDetailSchema>;
export type FeedTag = z.infer<typeof feedTagSchema>;
export type FeedReason = z.infer<typeof feedReasonSchema>;
export type FeedTask = z.infer<typeof feedTaskSchema>;
export type FeedCard = z.infer<typeof feedCardSchema>;
export type FeedPage = z.infer<typeof feedPageSchema>;

export function isFeedPostType(value: string): value is FeedPostType {
  return (FEED_POST_TYPES as readonly string[]).includes(value);
}
