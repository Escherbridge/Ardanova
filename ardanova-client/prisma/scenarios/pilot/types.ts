// Shapes for the pilot scenario data; see README.md in this directory.

export type IndustrySlug =
  | "construction"
  | "manufacturing"
  | "agriculture-food"
  | "robotics"
  | "energy-utilities"
  | "public-sector"
  | "finance"
  | "software"
  | "health-life-sciences"
  | "logistics-mobility";

export type Stage = "idea" | "building" | "piloting" | "funded" | "shipped";

export type ProjectRoleName =
  | "FOUNDER"
  | "LEADER"
  | "CORE_CONTRIBUTOR"
  | "CONTRIBUTOR"
  | "OBSERVER";

export interface PersonSpec {
  key: string;
  name: string;
  headline: string;
  location: string;
  skills: readonly string[];
  bio: string;
  /** Days before the anchor date the member joined. */
  joinedDaysAgo: number;
  userType?:
    | "INNOVATOR"
    | "SUPPORTER"
    | "VOLUNTEER"
    | "FREELANCER"
    | "SME_OWNER";
}

/** o open, c claimed, r in review, d done, b blocked. */
export type TaskState = "o" | "c" | "r" | "d" | "b";
/** f feature, d design, r research, t testing, m maintenance, x documentation, o other. */
export type TaskKind = "f" | "d" | "r" | "t" | "m" | "x" | "o";

/** [title, detail, state, hours, skills, kind, assignee member key, milestone index] */
export type TaskTuple = readonly [
  title: string,
  detail: string,
  state: TaskState,
  hours: number,
  skills: string,
  kind: TaskKind,
  assignee?: string | null,
  milestone?: number,
];

/** p planned, w in progress, d completed. Offset in days from the anchor (negative = past). */
export type MilestoneTuple = readonly [
  title: string,
  detail: string,
  state: "p" | "w" | "d",
  offsetDays: number,
];

export interface OpportunitySpec {
  title: string;
  type: "PROJECT_ROLE" | "FREELANCE" | "MENTORSHIP" | "COLLABORATION";
  level: "ENTRY" | "JUNIOR" | "MID" | "SENIOR" | "LEAD" | "EXPERT";
  role?: "LEADER" | "CORE_CONTRIBUTOR" | "CONTRIBUTOR";
  description: string;
  requirements: readonly string[];
  skills: readonly string[];
  /** How the work is recognised; sample terms, never cash. */
  terms: string;
  location: string;
  remote: boolean;
  /** Days before the anchor it opened. */
  openedDaysAgo: number;
  /** Poster member key; defaults to the founder. */
  poster?: string;
  status?: "OPEN" | "FILLED" | "CLOSED";
}

/** [days before the anchor, title, body, author member key (default founder)] */
export type UpdateTuple = readonly [
  daysAgo: number,
  title: string,
  body: string,
  author?: string,
];

export interface ProjectSpec {
  /** Stable slug and id seed. */
  key: string;
  title: string;
  industry: IndustrySlug;
  stage: Stage;
  /** PlantGeo or Aevani when the project belongs to one of the two named products. */
  product?: "plantgeo" | "aevani";
  founder: string;
  guild?: string;
  type:
    | "PRODUCT"
    | "SERVICE"
    | "PHYSICAL_BUILD"
    | "PROGRAM"
    | "RESEARCH"
    | "COOPERATIVE"
    | "OPEN_SOURCE"
    | "COMMUNITY"
    | "BUSINESS";
  duration:
    | "ONE_THREE_MONTHS"
    | "THREE_SIX_MONTHS"
    | "SIX_TWELVE_MONTHS"
    | "ONE_TWO_YEARS"
    | "ONGOING";
  categories: readonly string[];
  /** Reference tag slugs (see src/lib/taxonomy/tag-reference.ts) plus any free-form tags. */
  tags: readonly string[];
  /** Days before the anchor the project was published. */
  publishedDaysAgo: number;
  summary: string;
  problem: string;
  approach: string;
  audience: string;
  outcomes: string;
  timeline: string;
  /** Display-level demo figures in dollars. */
  funding?: { goal: number; raisedPercent: number; unitName: string };
  members: readonly (readonly [
    member: string,
    role: ProjectRoleName,
    joinedDaysAgo: number,
  ])[];
  milestones: readonly MilestoneTuple[];
  tasks: readonly TaskTuple[];
  opportunities: readonly OpportunitySpec[];
  updates: readonly UpdateTuple[];
}

export interface GuildSpec {
  key: string;
  name: string;
  description: string;
  specialties: readonly string[];
  owner: string;
  location: string;
  /** Members besides the owner: [member key, role, joined days ago]. */
  members: readonly (readonly [
    string,
    "ADMIN" | "MANAGER" | "MEMBER" | "APPRENTICE",
    number,
  ])[];
  foundedDaysAgo: number;
  updates: readonly (readonly [daysAgo: number, title: string, body: string])[];
  reviews?: readonly (readonly [
    reviewer: string,
    rating: number,
    comment: string,
    daysAgo: number,
  ])[];
}

export interface EventSpec {
  key: string;
  title: string;
  type:
    | "MEETING"
    | "WORKSHOP"
    | "WEBINAR"
    | "TOWN_HALL"
    | "CRITIQUE"
    | "HACKATHON"
    | "SOCIAL";
  description: string;
  organizer: string;
  project?: string;
  guild?: string;
  /** Days from the anchor: negative is past. */
  startOffsetDays: number;
  startHour: number;
  durationHours: number;
  location: string;
  online: boolean;
  maxAttendees?: number;
  attendees: readonly string[];
  timezone: string;
  /** When it was scheduled (days before the anchor). */
  scheduledDaysAgo: number;
}

export interface ProposalSpec {
  key: string;
  project: string;
  creator: string;
  type: "GOVERNANCE" | "STRATEGIC" | "OPERATIONAL" | "CONSTITUTIONAL";
  title: string;
  description: string;
  options: readonly string[];
  state:
    | "DRAFT"
    | "ACTIVE"
    | "PASSED"
    | "REJECTED"
    | "EXPIRED"
    | "EXECUTED"
    | "CANCELLED";
  quorum: number;
  threshold: number;
  /** Days from the anchor the vote opened (negative = past) and its length. */
  votingStartOffsetDays: number;
  votingLengthDays: number;
  /** Votes: [member key, option index, reason]. */
  votes: readonly (readonly [string, number, string?])[];
  createdDaysAgo: number;
}

export interface ProductSpec {
  key: string;
  project: string;
  seller: string;
  name: string;
  description: string;
  category: string;
  sku: string;
  /** Sample list price in dollars; a display figure only. */
  price: number;
  daysAgo: number;
}

/** A member's own short post (no source row), with hashtags. */
export interface PostSpec {
  author: string;
  project?: string;
  guild?: string;
  daysAgo: number;
  title?: string;
  content: string;
  tags: readonly string[];
  likedBy?: readonly string[];
}
