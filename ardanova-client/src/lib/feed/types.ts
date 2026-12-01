import type {
  FeedCard,
  FeedPostType,
  FeedTask,
} from "~/lib/contracts/feed-contract";

export type {
  FeedDetail,
  FeedNewSince,
  FeedPriority,
  FeedSubjectKind,
  FeedTag,
  FeedTaskStateCode,
  FeedView,
} from "~/lib/contracts/feed-contract";

/** PostType values the feed kit maps: exactly the contract's `FEED_POST_TYPES` (HELP_WANTED included). */
export type KnownFeedPostType = FeedPostType;

/** A HELP_WANTED card's task facts: the contract's `feedTaskSchema`. Optional on every other card. */
export type FeedTaskFacts = FeedTask;

/**
 * A feed card as the kit reads it: exactly a parsed `feed.getPage` card (task facts and opportunity slug included).
 * See components/feed/AGENTS.md §Inputs.
 */
export type FeedKitCard = FeedCard;

/** The project or guild a card belongs to: what the subject chip names and Follow targets. */
export interface FeedSubject {
  type: "project" | "guild";
  id: string;
  name: string;
  href: string;
  /** Stable key for per-subject state, e.g. "project:abc". */
  key: string;
}

/** A card's subject (what it is about): a parsed card's `subject`, kind already safe-fallbacked. */
export type FeedCardSubject = NonNullable<FeedCard["subject"]>;

/** The object's state chip: a parsed card's `state`. Absent when none, or when the reader may not read the object. */
export type FeedCardState = NonNullable<FeedCard["state"]>;

/** A card's activity: a parsed card's `activity` (count and the latest three, newest first). */
export type FeedCardActivity = NonNullable<FeedCard["activity"]>;

/** Per-kind public facts of a card's object: a parsed card's `detail`. */
export type FeedCardDetail = NonNullable<FeedCard["detail"]>;

/** Labels for the hashtags the Tag table knows: a parsed card's `tags`. */
export type FeedCardTags = NonNullable<FeedCard["tags"]>;
