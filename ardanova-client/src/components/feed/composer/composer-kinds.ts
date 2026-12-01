import type { FeedSubjectKind } from "~/lib/contracts/feed-contract";

/** What the composer is posting; "introduction" is offered only when a preset asks for it. */
export type ComposerKind = "update" | "ask" | "share" | "introduction";

export const COMPOSER_KINDS: readonly { id: ComposerKind; label: string }[] = [
  { id: "update", label: "Update" },
  { id: "ask", label: "Ask for help" },
  { id: "share", label: "Share something of mine" },
];

export const INTRODUCTION_KIND = {
  id: "introduction",
  label: "Introduction",
} as const;

/** Placeholders the update field rotates through; hints only, never post types. */
export const UPDATE_PLACEHOLDERS = [
  "What moved?",
  "What's stuck?",
  "Who can help?",
] as const;

/** An object a member can put in the feed (a NOTE and a MEMBER card are not objects they pick). */
export type ShareKind = Exclude<FeedSubjectKind, "NOTE" | "MEMBER">;

export interface ShareKindSpec {
  kind: ShareKind;
  /** Singular, as in "Share project". */
  label: string;
  plural: string;
  /** The existing create page, or null where the app has none. */
  createHref: string | null;
}

const RETURN_TO = "?returnTo=/dashboard";

export const SHARE_KINDS: readonly ShareKindSpec[] = [
  {
    kind: "PROJECT",
    label: "Project",
    plural: "Projects",
    createHref: `/projects/create${RETURN_TO}`,
  },
  {
    kind: "TASK",
    label: "Task",
    plural: "Tasks",
    createHref: `/tasks/create${RETURN_TO}`,
  },
  {
    kind: "OPPORTUNITY",
    label: "Job post",
    plural: "Job posts",
    createHref: `/opportunities/create${RETURN_TO}`,
  },
  {
    kind: "EVENT",
    label: "Event",
    plural: "Events",
    createHref: `/events/create${RETURN_TO}`,
  },
  {
    kind: "GUILD",
    label: "Guild",
    plural: "Guilds",
    createHref: `/guilds/create${RETURN_TO}`,
  },
  {
    kind: "PROPOSAL",
    label: "Proposal",
    plural: "Proposals",
    createHref: `/governance/create${RETURN_TO}`,
  },
  {
    kind: "PRODUCT",
    label: "Shop item",
    plural: "Shop items",
    createHref: null,
  },
];

export const shareKindSpec = (kind: ShareKind): ShareKindSpec =>
  SHARE_KINDS.find((spec) => spec.kind === kind) ?? SHARE_KINDS[0];

/** Every kind a card can be about, with the words the filter chips and empty states use. */
export const FEED_KIND_LABELS: Record<
  FeedSubjectKind,
  { label: string; plural: string }
> = {
  NOTE: { label: "Update", plural: "Updates" },
  PROJECT: { label: "Project", plural: "Projects" },
  TASK: { label: "Task", plural: "Tasks" },
  OPPORTUNITY: { label: "Job post", plural: "Job posts" },
  EVENT: { label: "Event", plural: "Events" },
  GUILD: { label: "Guild", plural: "Guilds" },
  PROPOSAL: { label: "Proposal", plural: "Proposals" },
  PRODUCT: { label: "Shop item", plural: "Shop items" },
  MEMBER: { label: "Member", plural: "Members" },
};
