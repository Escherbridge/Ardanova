import type { FeedSocial } from "~/lib/contracts/feed-contract";

import type { FeedKitCard } from "./types";

/** One client mapper per kind: a list page's row becomes the feed card the stream renders (see components/feed/AGENTS.md §One card). */

interface Person {
  id: string;
  name: string | null | undefined;
  image?: string | null;
}

/**
 * A list row's card plus its object's feed post: the card takes the post's id, counters, activity and the reader's follow,
 * so a like, reply or Follow acts on the post exactly as on the stream. No post: the row is returned as mapped.
 */
export function withSocial(
  card: FeedKitCard,
  social: FeedSocial | undefined,
): FeedKitCard {
  if (!social) return card;
  return {
    ...card,
    id: social.postId,
    counters: social.counters,
    viewer: social.viewer,
    activity: social.activity,
    project: card.project ?? social.project,
    guild: card.guild ?? social.guild,
  };
}

const iso = (when: Date | string): string => new Date(when).toISOString();

const sentence = (code: string): string =>
  code
    .trim()
    .toLowerCase()
    .replace(/[_\s]+/g, " ")
    .replace(/^./, (letter) => letter.toUpperCase());

const stateOf = (
  code: string,
  label: string,
  changedAt: Date | string,
): FeedKitCard["state"] => ({
  code,
  label,
  changedAt: iso(changedAt),
  actorName: null,
});

/** Free-text labels (project tags, guild specialties, skills) as the stream's hashtag slugs plus their display labels. */
export function tagFieldsOf(
  labels: readonly string[],
): Pick<FeedKitCard, "hashtags" | "tags"> {
  const seen = new Map<string, string>();
  for (const label of labels) {
    const slug = label
      .trim()
      .toLowerCase()
      .replace(/[^\p{L}\p{N}]+/gu, "-")
      .replace(/^-+|-+$/g, "");
    if (slug.length >= 2 && slug.length <= 40 && !seen.has(slug)) {
      seen.set(slug, label.trim());
    }
  }
  return {
    hashtags: [...seen.keys()],
    tags: [...seen].map(([slug, label]) => ({ slug, label, kind: "TAG" })),
  };
}

function baseCard(
  id: string,
  author: Person,
  occurredAt: Date | string,
  overrides: Partial<FeedKitCard>,
): FeedKitCard {
  return {
    id,
    postType: "POST",
    sourceType: null,
    occurredAt: iso(occurredAt),
    author: {
      id: author.id,
      name: author.name ?? null,
      image: author.image ?? null,
    },
    title: null,
    body: "",
    bodyIsUserWritten: false,
    hashtags: [],
    project: null,
    guild: null,
    opportunity: null,
    event: null,
    funding: null,
    thread: null,
    counters: { likes: 0, replies: 0, shares: 0 },
    viewer: { isMember: false, isFollowing: false, canClaim: false },
    isDiscovery: false,
    reasons: [],
    ...overrides,
  };
}

const projectLink = (project: {
  id: string;
  name: string;
  slug: string;
}): FeedKitCard["project"] =>
  project.slug
    ? {
        id: project.id,
        title: project.name,
        slug: project.slug,
        summary: null,
        sectors: [],
      }
    : null;

export interface ProposalRow {
  id: string;
  title: string;
  description: string;
  status: string;
  createdAt: Date;
  votingEnds: Date | null;
  creator: { id: string; name: string; avatar?: string };
  project: { id: string; name: string; slug: string };
}

/** An open proposal is OPENED (the stream's word); a decided one keeps its status as state and outcome. */
export function proposalCard(row: ProposalRow): FeedKitCard {
  const open = row.status === "Active";
  const code = open ? "OPENED" : row.status.toUpperCase();
  return baseCard(
    row.id,
    { ...row.creator, image: row.creator.avatar },
    row.createdAt,
    {
      postType: "PROPOSAL",
      subject: { kind: "PROPOSAL", id: row.id },
      title: row.title,
      body: row.description,
      bodyIsUserWritten: row.description.length > 0,
      project: projectLink(row.project),
      state: stateOf(code, open ? "Opened" : row.status, row.createdAt),
      detail: {
        proposal: {
          closesAt: row.votingEnds ? iso(row.votingEnds) : null,
          outcome: open ? null : code,
        },
      },
    },
  );
}

export interface GuildRow {
  id: string;
  name: string;
  slug: string;
  description?: string | null;
  logo: string | null | undefined;
  createdAt: string;
  membersCount: number;
  projectsCount: number;
  specialties?: readonly string[];
}

/** A guild row has no founder name, so the guild itself stands in as the author. */
export function guildCard(row: GuildRow): FeedKitCard {
  return baseCard(
    row.id,
    { id: row.id, name: row.name, image: row.logo },
    row.createdAt,
    {
      postType: "GUILD_FOUNDED",
      subject: { kind: "GUILD", id: row.id },
      title: row.name,
      ...tagFieldsOf(row.specialties ?? []),
      guild: { id: row.id, name: row.name, slug: row.slug },
      detail: {
        guild: {
          description: row.description?.trim() || null,
          memberCount: row.membersCount,
          projectCount: row.projectsCount,
        },
      },
    },
  );
}

export interface EventRow {
  id: string;
  title: string;
  description: string;
  startsAt: Date;
  endsAt: Date;
  location: string | null;
  state: "scheduled" | "live" | "ended";
  organizer: { name: string; avatar: string };
}

const EVENT_STATE_CODE = {
  scheduled: ["SCHEDULED", "Scheduled"],
  live: ["LIVE", "Live"],
  ended: ["ENDED", "Ended"],
} as const;

export function eventCard(row: EventRow): FeedKitCard {
  const [code, label] = EVENT_STATE_CODE[row.state];
  return baseCard(
    row.id,
    { id: row.id, name: row.organizer.name, image: row.organizer.avatar },
    row.startsAt,
    {
      postType: "EVENT_SCHEDULED",
      subject: { kind: "EVENT", id: row.id },
      title: row.title,
      body: row.description,
      bodyIsUserWritten: row.description.length > 0,
      event: {
        id: row.id,
        title: row.title,
        startsAt: iso(row.startsAt),
      },
      state: stateOf(code, label, row.startsAt),
      detail: {
        event: {
          startsAt: iso(row.startsAt),
          endsAt: iso(row.endsAt),
          location: row.location,
        },
      },
    },
  );
}

export interface OpportunityRow {
  id: string;
  slug?: string | null;
  title: string;
  description: string;
  status?: string | null;
  createdAt: string;
  skills?: readonly string[];
  poster: Person;
}

export function opportunityCard(row: OpportunityRow): FeedKitCard {
  const status = row.status?.trim();
  return baseCard(row.id, row.poster, row.createdAt, {
    postType: "OPPORTUNITY_OPENED",
    subject: { kind: "OPPORTUNITY", id: row.id },
    title: row.title,
    ...tagFieldsOf(row.skills ?? []),
    body: row.description,
    bodyIsUserWritten: row.description.length > 0,
    opportunity: { id: row.id, title: row.title, slug: row.slug },
    state: status
      ? stateOf(status.toUpperCase(), sentence(status), row.createdAt)
      : null,
    detail: {
      opportunity: {
        role: null,
        keyRequirement: null,
        status: status ?? "",
      },
    },
  });
}

export interface ProjectRow {
  id: string;
  slug: string | null | undefined;
  title: string;
  status: string;
  createdAt: string;
  problemStatement: string;
  fundingPercent: number | null;
  tags?: readonly string[];
  creator: Person;
}

export function projectCard(row: ProjectRow): FeedKitCard {
  const routeId = row.slug || row.id;
  return baseCard(row.id, row.creator, row.createdAt, {
    postType: "PROJECT_LAUNCHED",
    subject: { kind: "PROJECT", id: row.id },
    title: row.title,
    ...tagFieldsOf(row.tags ?? []),
    project: {
      id: row.id,
      title: row.title,
      slug: routeId,
      summary: null,
      sectors: [],
    },
    funding:
      row.fundingPercent === null
        ? null
        : { percent: Math.round(row.fundingPercent) },
    state: stateOf(
      row.status.toUpperCase(),
      sentence(row.status),
      row.createdAt,
    ),
    detail: { project: { problem: row.problemStatement, stage: row.status } },
  });
}
