// Turns the scenario data into Prisma rows with deterministic ids. Pure: no database access.
import type { Prisma } from "@prisma/client";

import {
  EVENTS,
  GUILDS,
  PEOPLE,
  POSTS,
  PRODUCTS,
  PROJECTS,
  PROJECT_BY_KEY,
  PROPOSALS,
  REFERENCE_TAG_SLUGS,
} from "./scenario";
import { applyGeo } from "./geo";
import type { ProjectSpec, TaskKind, TaskState } from "./types";

/** Every row the seed writes has an id starting with this; removal deletes by it. */
export const PILOT_ID_PREFIX = "pilot-";
/** `.test` is reserved (RFC 2606): no mail is delivered and no one can own the address. */
export const DEMO_EMAIL_DOMAIN = "pilot.ardanova.test";
export const DEMO_BIO_NOTE =
  "Demo account from the PrimusNeo pilot scenario. Not a real person.";

const DAY = 24 * 60 * 60 * 1000;
const HOUR = 60 * 60 * 1000;

export const pilotId = (kind: string, ...parts: (string | number)[]): string =>
  `${PILOT_ID_PREFIX}${kind}-${parts.join("-")}`;

/** FNV-1a: a small stable hash for deterministic pseudo-random choices. */
const hash = (text: string): number => {
  let value = 2166136261;
  for (let index = 0; index < text.length; index += 1) {
    value = Math.imul(value ^ text.charCodeAt(index), 16777619);
  }
  return value >>> 0;
};
const pick = (seed: string, modulus: number): number => hash(seed) % modulus;

const slugify = (text: string): string =>
  text
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, "-")
    .replace(/^-+|-+$/g, "");

/** A skill a demo opportunity asks for; the database side resolves the text to a taxonomy node. */
export interface OpportunitySkillSeed {
  id: string;
  opportunityId: string;
  skill: string;
}

export interface ScenarioRows {
  anchor: Date;
  places: Prisma.PlaceCreateManyInput[];
  users: Prisma.UserCreateManyInput[];
  userSkills: Prisma.UserSkillCreateManyInput[];
  userFollows: Prisma.UserFollowCreateManyInput[];
  guilds: Prisma.GuildCreateManyInput[];
  guildMembers: Prisma.GuildMemberCreateManyInput[];
  guildUpdates: Prisma.GuildUpdateCreateManyInput[];
  guildReviews: Prisma.GuildReviewCreateManyInput[];
  guildFollows: Prisma.GuildFollowCreateManyInput[];
  projects: Prisma.ProjectCreateManyInput[];
  projectTags: Prisma.ProjectTagCreateManyInput[];
  projectMembers: Prisma.ProjectMemberCreateManyInput[];
  projectMilestones: Prisma.ProjectMilestoneCreateManyInput[];
  projectTasks: Prisma.ProjectTaskCreateManyInput[];
  projectUpdates: Prisma.ProjectUpdateCreateManyInput[];
  projectFollows: Prisma.ProjectFollowCreateManyInput[];
  tokenConfigs: Prisma.ProjectTokenConfigCreateManyInput[];
  opportunities: Prisma.OpportunityCreateManyInput[];
  opportunitySkills: OpportunitySkillSeed[];
  events: Prisma.EventCreateManyInput[];
  eventAttendees: Prisma.EventAttendeeCreateManyInput[];
  proposals: Prisma.ProposalCreateManyInput[];
  votes: Prisma.VoteCreateManyInput[];
  products: Prisma.ProductCreateManyInput[];
  posts: Prisma.PostCreateManyInput[];
  postLikes: Prisma.PostLikeCreateManyInput[];
}

/** Floor to the hour so two runs in the same hour agree without an explicit anchor. */
export const defaultAnchor = (): Date =>
  new Date(Math.floor(Date.now() / HOUR) * HOUR);

const TASK_STATUS: Record<
  TaskState,
  Prisma.ProjectTaskCreateManyInput["status"]
> = {
  o: "TODO",
  c: "IN_PROGRESS",
  r: "REVIEW",
  d: "COMPLETED",
  b: "BLOCKED",
};
const TASK_TYPE: Record<
  TaskKind,
  Prisma.ProjectTaskCreateManyInput["taskType"]
> = {
  f: "FEATURE",
  d: "DESIGN",
  r: "RESEARCH",
  t: "TESTING",
  m: "MAINTENANCE",
  x: "DOCUMENTATION",
  o: "OTHER",
};
const effortFor = (hours: number): "XS" | "S" | "M" | "L" | "XL" =>
  hours <= 4
    ? "XS"
    : hours <= 10
      ? "S"
      : hours <= 20
        ? "M"
        : hours <= 40
          ? "L"
          : "XL";

const PROJECT_STATUS: Record<
  ProjectSpec["stage"],
  Prisma.ProjectCreateManyInput["status"]
> = {
  idea: "SEEKING_SUPPORT",
  building: "IN_PROGRESS",
  piloting: "IN_PROGRESS",
  funded: "FUNDED",
  shipped: "COMPLETED",
};

const GATE_STATUS: Record<
  ProjectSpec["stage"],
  "FUNDING" | "ACTIVE" | "SUCCEEDED"
> = {
  idea: "FUNDING",
  building: "FUNDING",
  piloting: "FUNDING",
  funded: "ACTIVE",
  shipped: "SUCCEEDED",
};

const TOKEN_DISCLOSURE =
  "Demo data from the pilot scenario. These sample units are not issued, sold or redeemable, and the funding figures are illustrative.";

/** Ages past 60 days are compressed so the whole scenario sits inside roughly the last 90 days. */
const compress = (days: number): number =>
  days <= 60 ? days : 60 + (days - 60) * 0.4;

export function buildScenario(anchor: Date = defaultAnchor()): ScenarioRows {
  const ago = (days: number, seed: string): Date =>
    new Date(anchor.getTime() - compress(days) * DAY - pick(seed, 8) * HOUR);
  /** A date relative to the anchor; past offsets are compressed the same way as `ago`. */
  const shift = (offsetDays: number): Date =>
    new Date(
      anchor.getTime() +
        (offsetDays < 0 ? -compress(-offsetDays) : offsetDays) * DAY,
    );
  const userId = (key: string) => pilotId("user", key);
  const projectId = (key: string) => pilotId("project", key);
  const guildId = (key: string) => pilotId("guild", key);

  const rows: ScenarioRows = {
    anchor,
    places: [],
    users: [],
    userSkills: [],
    userFollows: [],
    guilds: [],
    guildMembers: [],
    guildUpdates: [],
    guildReviews: [],
    guildFollows: [],
    projects: [],
    projectTags: [],
    projectMembers: [],
    projectMilestones: [],
    projectTasks: [],
    projectUpdates: [],
    projectFollows: [],
    tokenConfigs: [],
    opportunities: [],
    opportunitySkills: [],
    events: [],
    eventAttendees: [],
    proposals: [],
    votes: [],
    products: [],
    posts: [],
    postLikes: [],
  };

  // Members: no credentials, no linked account, an undeliverable address, and a bio note saying so.
  for (const person of PEOPLE) {
    const seed = person.key;
    const xp = 40 + pick(`${seed}:xp`, 1800);
    rows.users.push({
      id: userId(person.key),
      email: `${person.key}@${DEMO_EMAIL_DOMAIN}`,
      name: person.name,
      image: null, // initials fallback in the avatar component; no hotlinks
      bio: `${person.headline}. ${person.bio}\n\n${DEMO_BIO_NOTE}`,
      location: person.location,
      role: "INDIVIDUAL",
      userType: person.userType ?? "INNOVATOR",
      // The member-facing "verified" tier (not PRO: that comes only from an AZOA-attested identity).
      verificationLevel: "VERIFIED",
      totalXP: xp,
      level: 1 + Math.floor(Math.sqrt(xp / 40)),
      tier: xp > 1400 ? "GOLD" : xp > 700 ? "SILVER" : "BRONZE",
      createdAt: ago(8 + ((person.joinedDaysAgo - 52) * 80) / 68, seed),
      updatedAt: ago(4, `${seed}:upd`),
    });
    person.skills.forEach((skill, index) => {
      rows.userSkills.push({
        id: pilotId("userskill", person.key, index),
        userId: userId(person.key),
        skill,
        level: 2 + pick(`${seed}:${skill}`, 4),
      });
    });
  }
  const joinedAt = (_key: string, daysAgo: number, seed: string): Date =>
    ago(daysAgo, seed);

  // Guilds.
  for (const guild of GUILDS) {
    const id = guildId(guild.key);
    const reviews = guild.reviews ?? [];
    const rating = reviews.length
      ? reviews.reduce((sum, [, stars]) => sum + stars, 0) / reviews.length
      : null;
    const guildProjects = PROJECTS.filter(
      (project) => project.guild === guild.key,
    );
    rows.guilds.push({
      id,
      name: guild.name,
      slug: guild.key,
      description: guild.description,
      email: `${guild.key}@${DEMO_EMAIL_DOMAIN}`,
      specialties: guild.specialties.join(", "),
      address: guild.location,
      isVerified: guild.members.length >= 4,
      rating,
      reviewsCount: reviews.length,
      projectsCount: guildProjects.length,
      membersCount: guild.members.length + 1,
      createdAt: ago(guild.foundedDaysAgo, id),
      updatedAt: ago(guild.foundedDaysAgo - 1, `${id}:u`),
      ownerId: userId(guild.owner),
    });
    rows.guildMembers.push({
      id: pilotId("guildmember", guild.key, guild.owner),
      guildId: id,
      userId: userId(guild.owner),
      role: "OWNER",
      joinedAt: ago(guild.foundedDaysAgo, id),
    });
    for (const [member, role, daysAgo] of guild.members) {
      rows.guildMembers.push({
        id: pilotId("guildmember", guild.key, member),
        guildId: id,
        userId: userId(member),
        role,
        // Admins join with the founding; everyone else trickles in over the guild's life.
        joinedAt: joinedAt(
          member,
          role === "ADMIN"
            ? Math.min(daysAgo, guild.foundedDaysAgo - 1)
            : 4 +
                pick(
                  `${id}:${member}:join`,
                  Math.max(guild.foundedDaysAgo - 8, 1),
                ),
          `${id}:${member}`,
        ),
      });
    }
    guild.updates.forEach(([daysAgo, title, content], index) => {
      rows.guildUpdates.push({
        id: pilotId("guildupdate", guild.key, index),
        guildId: id,
        createdById: userId(guild.owner),
        title,
        content,
        createdAt: ago(daysAgo, `${id}:up${index}`),
      });
    });
    reviews.forEach(([reviewer, stars, comment, daysAgo]) => {
      rows.guildReviews.push({
        id: pilotId("guildreview", guild.key, reviewer),
        guildId: id,
        userId: userId(reviewer),
        rating: stars,
        comment,
        createdAt: ago(daysAgo, `${id}:rv:${reviewer}`),
      });
    });
  }

  // Projects and everything under them.
  const topByActivity = [...PROJECTS]
    .sort((a, b) => a.publishedDaysAgo - b.publishedDaysAgo)
    .slice(0, 6)
    .map((project) => project.key);

  for (const project of PROJECTS) {
    const id = projectId(project.key);
    const publishedAt = ago(project.publishedDaysAgo, id);
    const createdAt = ago(project.publishedDaysAgo + 3, `${id}:c`);
    const hasProducts = PRODUCTS.some(
      (product) => product.project === project.key,
    );
    const stage = project.stage;
    const funding = project.funding;
    const goal = funding?.goal ?? null;
    const raised = funding
      ? Math.round((funding.goal * funding.raisedPercent) / 100)
      : 0;
    const fundedAt =
      stage === "funded" || stage === "shipped"
        ? ago(Math.max(project.publishedDaysAgo - 30, 6), `${id}:f`)
        : null;
    const completedAt =
      stage === "shipped"
        ? ago(Math.max(project.publishedDaysAgo - 55, 3), `${id}:done`)
        : null;
    const trendingIndex = topByActivity.indexOf(project.key);

    rows.projects.push({
      id,
      title: project.title,
      slug: project.key,
      description: [
        project.summary,
        "",
        project.problem,
        "",
        project.approach,
      ].join("\n"),
      summary: project.summary,
      problemStatement: project.problem,
      solution: project.approach,
      categories: project.categories.join(","),
      projectType: project.type,
      duration: project.duration,
      status: PROJECT_STATUS[stage],
      fundingGoal: goal,
      fundingGoalUnit: "USD",
      currentFunding: raised,
      supportersCount: 0,
      votesCount: 0,
      viewsCount: 40 + pick(`${id}:v`, 900),
      featured: trendingIndex >= 0 && trendingIndex < 3,
      isTrending: trendingIndex >= 0,
      trendingScore: trendingIndex >= 0 ? 90 - trendingIndex * 9 : 0,
      trendingRank: trendingIndex >= 0 ? trendingIndex + 1 : null,
      trendingAt: trendingIndex >= 0 ? ago(1, `${id}:t`) : null,
      tags: project.tags.join(","),
      targetAudience: project.audience,
      expectedImpact: project.outcomes,
      timeline: project.timeline,
      createdAt,
      updatedAt: ago(Math.min(project.updates.at(0)?.[0] ?? 3, 3), `${id}:u`),
      publishedAt,
      fundedAt,
      completedAt,
      commerceEnabled: hasProducts,
      storefrontDescription: hasProducts
        ? `Sample shop for ${project.title}. Demo listings only; nothing here can be bought.`
        : null,
      createdById: userId(project.founder),
      assignedGuildId: project.guild ? guildId(project.guild) : null,
    });

    for (const tag of project.tags) {
      if (REFERENCE_TAG_SLUGS.has(tag)) {
        rows.projectTags.push({
          id: pilotId("projecttag", project.key, tag),
          projectId: id,
          tagId: `tag_${tag}`,
          createdAt: publishedAt,
        });
      }
    }
    // The industry tag always names the project's own industry.
    if (!project.tags.includes(project.industry)) {
      throw new Error(
        `${project.key} is missing its industry tag ${project.industry}`,
      );
    }

    for (const [member, role, daysAgo] of project.members) {
      rows.projectMembers.push({
        id: pilotId("projectmember", project.key, member),
        projectId: id,
        userId: userId(member),
        role,
        shareBalance: 0,
        votingPower: 1,
        // The founder and lead are there at publication; the rest of the team arrives over the project's life.
        joinedAt: joinedAt(
          member,
          role === "FOUNDER" || role === "LEADER"
            ? Math.min(daysAgo, project.publishedDaysAgo)
            : 3 +
                pick(
                  `${id}:m:${member}:join`,
                  Math.max(project.publishedDaysAgo - 5, 1),
                ),
          `${id}:m:${member}`,
        ),
        invitedById: role === "FOUNDER" ? null : userId(project.founder),
      });
    }

    const milestoneDates: Date[] = [];
    project.milestones.forEach(([title, detail, state, offsetDays], index) => {
      const target = shift(offsetDays);
      milestoneDates.push(target);
      const status =
        state === "d" ? "COMPLETED" : state === "w" ? "IN_PROGRESS" : "PLANNED";
      rows.projectMilestones.push({
        id: pilotId("milestone", project.key, index),
        projectId: id,
        title,
        description: detail,
        targetDate: target,
        completedAt: state === "d" ? target : null,
        status,
        priority: index === 0 ? "HIGH" : "MEDIUM",
        order: index,
        createdAt: createdAt,
        updatedAt: state === "d" ? target : ago(2, `${id}:ms${index}`),
        assigneeId:
          state === "p"
            ? null
            : userId(
                project.members[Math.min(1, project.members.length - 1)][0],
              ),
      });
    });

    project.tasks.forEach(
      (
        [title, detail, state, hours, skills, kind, assignee, milestone],
        index,
      ) => {
        const taskId = pilotId("task", project.key, index);
        const milestoneDate =
          milestone === undefined ? undefined : milestoneDates[milestone];
        const earliest = project.publishedDaysAgo - 2;
        const completedAt =
          state === "d"
            ? milestoneDate && milestoneDate.getTime() <= anchor.getTime()
              ? new Date(milestoneDate.getTime() - pick(`${taskId}:c`, 6) * DAY)
              : ago(
                  1 + pick(`${taskId}:c`, Math.max(earliest - 1, 1)),
                  `${taskId}:c`,
                )
            : null;
        const assignedTo =
          state === "o"
            ? null
            : (assignee ??
              project.members[
                1 + pick(taskId, Math.max(project.members.length - 1, 1))
              ][0]);
        rows.projectTasks.push({
          id: taskId,
          projectId: id,
          milestoneId:
            milestone === undefined
              ? null
              : pilotId("milestone", project.key, milestone),
          title,
          description: `${detail}\n\nSkills: ${skills}.`,
          status: TASK_STATUS[state],
          priority: state === "b" ? "URGENT" : hours >= 30 ? "HIGH" : "MEDIUM",
          taskType: TASK_TYPE[kind],
          effortEstimate: effortFor(hours),
          estimatedHours: hours,
          actualHours:
            state === "d"
              ? Math.max(
                  1,
                  Math.round(hours * (0.8 + pick(`${taskId}:h`, 5) / 10)),
                )
              : null,
          escrowStatus: "NONE",
          dueDate: milestoneDate ?? null,
          completedAt,
          createdAt: ago(project.publishedDaysAgo - 1, `${taskId}:cr`),
          updatedAt:
            completedAt ?? ago(pick(`${taskId}:up`, 10), `${taskId}:up`),
          assignedToId: assignedTo ? userId(assignedTo) : null,
        });
      },
    );

    project.updates.forEach(([daysAgo, title, body, author], index) => {
      rows.projectUpdates.push({
        id: pilotId("update", project.key, index),
        projectId: id,
        userId: userId(author ?? project.founder),
        title,
        content: body,
        createdAt: ago(daysAgo, `${id}:pu${index}`),
      });
    });

    project.opportunities.forEach((opportunity, index) => {
      const oppId = pilotId("opportunity", project.key, index);
      const created = ago(opportunity.openedDaysAgo, oppId);
      rows.opportunities.push({
        id: oppId,
        title: opportunity.title,
        slug: `${project.key}-${slugify(opportunity.title)}`,
        description: opportunity.description,
        type: opportunity.type,
        origin: "TEAM_POSITION",
        status: opportunity.status ?? "OPEN",
        experienceLevel: opportunity.level,
        requirements: opportunity.requirements
          .map((line) => `- ${line}`)
          .join("\n"),
        skills: opportunity.skills.join(", "),
        location: opportunity.location,
        isRemote: opportunity.remote,
        compensation: null,
        compensationDetails: opportunity.terms,
        deadline: new Date(anchor.getTime() + (21 + pick(oppId, 40)) * DAY),
        createdAt: created,
        updatedAt: created,
        posterId: userId(opportunity.poster ?? project.founder),
        guildId: null,
        projectId: id,
        projectRole: opportunity.role ?? null,
      });
      opportunity.skills.forEach((skill) => {
        rows.opportunitySkills.push({
          id: pilotId("oppskill", project.key, index, slugify(skill)),
          opportunityId: oppId,
          skill,
        });
      });
    });

    // Display-level funding only: a config row no worker selects (see README, "Why the money rows are inert").
    if (funding && goal !== null) {
      const configId = pilotId("tokencfg", project.key);
      rows.tokenConfigs.push({
        id: configId,
        projectId: id,
        assetName: `${project.title} sample units`,
        unitName: funding.unitName,
        totalSupply: 1_000_000,
        allocatedSupply: 0,
        distributedSupply: 0,
        reservedSupply: 0,
        status: "PENDING",
        createdAt: publishedAt,
        updatedAt: ago(
          Math.max(
            2,
            Math.round(
              project.publishedDaysAgo *
                (1 - Math.min(funding.raisedPercent, 100) / 130),
            ),
          ),
          `${configId}:u`,
        ),
        fundingGoal: goal,
        fundingRaised: raised,
        gateStatus: GATE_STATUS[stage],
        contributorSupply: 400_000,
        investorSupply: 500_000,
        founderSupply: 100_000,
        successCriteria: project.outcomes,
        unitsDisclosure: TOKEN_DISCLOSURE,
      });
    }
  }

  // Events.
  const guildOf = (key?: string) => (key ? guildId(key) : null);
  for (const event of EVENTS) {
    const id = pilotId("event", event.key);
    const past = event.startOffsetDays < 0;
    const start = new Date(anchor);
    start.setUTCHours(event.startHour, 0, 0, 0);
    start.setTime(
      shift(event.startOffsetDays).getTime() -
        anchor.getTime() +
        start.getTime(),
    );
    const end = new Date(start.getTime() + event.durationHours * HOUR);
    const attendees = [...new Set(event.attendees)];
    const created = ago(event.scheduledDaysAgo, id);
    rows.events.push({
      id,
      title: event.title,
      slug: event.key,
      description: event.description,
      type: event.type,
      visibility: "PUBLIC",
      status: past ? "COMPLETED" : "SCHEDULED",
      location: event.location,
      isOnline: event.online,
      meetingUrl: null,
      timezone: event.timezone,
      startDate: start,
      endDate: end,
      maxAttendees: event.maxAttendees ?? null,
      attendeesCount: attendees.length,
      createdAt: created,
      updatedAt: created,
      organizerId: userId(event.organizer),
      projectId: event.project ? projectId(event.project) : null,
      guildId: guildOf(event.guild),
    });
    attendees.forEach((member) => {
      rows.eventAttendees.push({
        id: pilotId("attendee", event.key, member),
        eventId: id,
        userId: userId(member),
        status: past ? "ATTENDED" : "GOING",
        rsvpAt: new Date(
          created.getTime() + (1 + pick(`${id}:${member}`, 6)) * DAY,
        ),
        attendedAt: past ? start : null,
      });
    });
  }

  // Proposals and votes.
  for (const proposal of PROPOSALS) {
    const id = pilotId("proposal", proposal.key);
    const hasVoting = proposal.state !== "DRAFT";
    const votingStart = shift(proposal.votingStartOffsetDays);
    rows.proposals.push({
      id,
      projectId: projectId(proposal.project),
      creatorId: userId(proposal.creator),
      type: proposal.type,
      title: proposal.title,
      description: proposal.description,
      options: [...proposal.options],
      quorum: proposal.quorum,
      threshold: proposal.threshold,
      status: proposal.state,
      votingStart: hasVoting ? votingStart : null,
      votingEnd: hasVoting
        ? new Date(votingStart.getTime() + proposal.votingLengthDays * DAY)
        : null,
      createdAt: ago(proposal.createdDaysAgo, id),
      updatedAt: hasVoting
        ? new Date(Math.min(votingStart.getTime(), anchor.getTime()))
        : ago(proposal.createdDaysAgo, id),
    });
    proposal.votes.forEach(([voter, choice, reason], index) => {
      rows.votes.push({
        id: pilotId("vote", proposal.key, voter),
        proposalId: id,
        voterId: userId(voter),
        choice,
        weight: 1,
        reason: reason ?? null,
        createdAt: new Date(votingStart.getTime() + (index + 1) * 5 * HOUR),
      });
    });
  }

  // Shop.
  for (const product of PRODUCTS) {
    const created = ago(product.daysAgo, product.key);
    rows.products.push({
      id: pilotId("product", product.key),
      projectId: projectId(product.project),
      name: product.name,
      description: `${product.description} (Demo listing: nothing here can be bought.)`,
      sku: product.sku,
      price: product.price,
      category: product.category,
      isActive: true,
      createdAt: created,
      updatedAt: created,
      userId: userId(product.seller),
    });
  }

  // Field notes with hashtags, and the likes on them.
  POSTS.forEach((post, index) => {
    const id = pilotId("post", index + 1);
    const created = ago(post.daysAgo, id);
    rows.posts.push({
      id,
      authorId: userId(post.author),
      projectId: post.project ? projectId(post.project) : null,
      type: "POST",
      visibility: "PUBLIC",
      content: post.content,
      hashtags: [...post.tags],
      likesCount: post.likedBy?.length ?? 0,
      commentsCount: 0,
      sharesCount: 0,
      viewsCount: 20 + pick(`${id}:v`, 300),
      createdAt: created,
      updatedAt: created,
    });
    for (const liker of post.likedBy ?? []) {
      rows.postLikes.push({
        id: pilotId("like", index + 1, liker),
        postId: id,
        userId: userId(liker),
        createdAt: new Date(
          created.getTime() + (1 + pick(`${id}:${liker}`, 40)) * HOUR,
        ),
      });
    }
  });

  // Graph: people follow teammates and nearby work; projects and guilds are followed by their circle.
  const followKeys = new Set<string>();
  const addFollow = (follower: string, following: string, daysAgo: number) => {
    if (follower === following) return;
    const key = `${follower}>${following}`;
    if (followKeys.has(key)) return;
    followKeys.add(key);
    rows.userFollows.push({
      id: pilotId("follow", follower, following),
      followerId: userId(follower),
      followingId: userId(following),
      createdAt: ago(daysAgo, key),
    });
  };
  for (const project of PROJECTS) {
    const keys = project.members.map(([member]) => member);
    for (const member of keys) {
      addFollow(
        member,
        project.founder,
        20 + pick(`${project.key}:${member}`, 40),
      );
      addFollow(
        project.founder,
        member,
        10 + pick(`${member}:${project.key}`, 40),
      );
    }
  }
  for (const guild of GUILDS) {
    for (const [member] of guild.members)
      addFollow(member, guild.owner, 25 + pick(`${guild.key}:${member}`, 50));
  }
  // A few cross-industry follows so the graph is not only teams.
  PEOPLE.forEach((person, index) => {
    for (let hop = 1; hop <= 2; hop += 1) {
      const other = PEOPLE[(index * 7 + hop * 13) % PEOPLE.length];
      addFollow(person.key, other.key, 8 + pick(`${person.key}:${hop}`, 45));
    }
  });

  const projectFollowKeys = new Set<string>();
  const addProjectFollow = (member: string, key: string) => {
    const dedupe = `${member}>${key}`;
    if (projectFollowKeys.has(dedupe)) return;
    projectFollowKeys.add(dedupe);
    const project = PROJECT_BY_KEY.get(key);
    if (!project) throw new Error(`Unknown project ${key}`);
    rows.projectFollows.push({
      id: pilotId("projectfollow", member, key),
      userId: userId(member),
      projectId: projectId(key),
      notifyUpdates: true,
      notifyMilestones: true,
      notifyProposals: false,
      createdAt: ago(5 + pick(dedupe, project.publishedDaysAgo), dedupe),
    });
  };
  for (const project of PROJECTS) {
    for (const [member] of project.members)
      addProjectFollow(member, project.key);
  }
  PEOPLE.forEach((person, index) => {
    for (let hop = 1; hop <= 3; hop += 1) {
      addProjectFollow(
        person.key,
        PROJECTS[(index * 5 + hop * 11) % PROJECTS.length].key,
      );
    }
  });

  const guildFollowKeys = new Set<string>();
  PEOPLE.forEach((person, index) => {
    for (let hop = 0; hop < 2; hop += 1) {
      const guild = GUILDS[(index + hop * 4) % GUILDS.length];
      const dedupe = `${person.key}>${guild.key}`;
      if (guildFollowKeys.has(dedupe)) continue;
      guildFollowKeys.add(dedupe);
      rows.guildFollows.push({
        id: pilotId("guildfollow", person.key, guild.key),
        userId: userId(person.key),
        guildId: guildId(guild.key),
        notifyUpdates: true,
        notifyEvents: true,
        notifyProjects: false,
        createdAt: ago(6 + pick(dedupe, 60), dedupe),
      });
    }
  });

  alignUserCreation(rows);
  applyGeo(rows);
  return rows;
}

/**
 * No one acts before they exist. Authors, owners, organisers and anyone who attended or voted pull their
 * creation date back to just before that activity; joins, likes and follows move later instead, to just after.
 */
function alignUserCreation(rows: ScenarioRows): void {
  const earliest = new Map<string, number>();
  const pull = (id: string | null | undefined, at: unknown) => {
    if (!id || !(at instanceof Date)) return;
    const previous = earliest.get(id);
    if (previous === undefined || at.getTime() < previous)
      earliest.set(id, at.getTime());
  };
  rows.guilds.forEach((row) => pull(row.ownerId, row.createdAt));
  rows.guildMembers.forEach((row) =>
    row.role === "OWNER" || row.role === "ADMIN"
      ? pull(row.userId, row.joinedAt)
      : undefined,
  );
  rows.guildUpdates.forEach((row) => pull(row.createdById, row.createdAt));
  rows.projects.forEach((row) => pull(row.createdById, row.createdAt));
  rows.projectMembers.forEach((row) =>
    row.role === "FOUNDER" || row.role === "LEADER"
      ? pull(row.userId, row.joinedAt)
      : undefined,
  );
  rows.projectMilestones.forEach((row) => pull(row.assigneeId, row.createdAt));
  rows.projectTasks.forEach((row) =>
    pull(row.assignedToId, row.completedAt ?? row.updatedAt),
  );
  rows.projectUpdates.forEach((row) => pull(row.userId, row.createdAt));
  rows.opportunities.forEach((row) => pull(row.posterId, row.createdAt));
  rows.events.forEach((row) => pull(row.organizerId, row.createdAt));
  rows.eventAttendees.forEach((row) =>
    row.status === "ATTENDED" ? pull(row.userId, row.rsvpAt) : undefined,
  );
  rows.proposals.forEach((row) => pull(row.creatorId, row.createdAt));
  rows.votes.forEach((row) => pull(row.voterId, row.createdAt));
  rows.products.forEach((row) => pull(row.userId, row.createdAt));
  rows.posts.forEach((row) => pull(row.authorId, row.createdAt));

  const createdAt = new Map<string, number>();
  for (const user of rows.users) {
    const first = earliest.get(user.id!);
    const created = (user.createdAt as Date).getTime();
    const aligned =
      first !== undefined && first - DAY < created ? first - DAY : created;
    user.createdAt = new Date(aligned);
    user.updatedAt = new Date(
      Math.min(rows.anchor.getTime(), aligned + 3 * DAY),
    );
    createdAt.set(user.id!, aligned);
  }

  const later = (at: Date, ...users: (string | null | undefined)[]): Date => {
    const floor =
      Math.max(...users.map((id) => (id ? (createdAt.get(id) ?? 0) : 0))) + DAY;
    return new Date(
      Math.min(Math.max(at.getTime(), floor), rows.anchor.getTime() - HOUR),
    );
  };
  rows.guildMembers.forEach((row) =>
    row.role === "OWNER" || row.role === "ADMIN"
      ? undefined
      : (row.joinedAt = later(row.joinedAt as Date, row.userId)),
  );
  rows.projectMembers.forEach((row) =>
    row.role === "FOUNDER" || row.role === "LEADER"
      ? undefined
      : (row.joinedAt = later(row.joinedAt as Date, row.userId)),
  );
  rows.guildReviews.forEach(
    (row) => (row.createdAt = later(row.createdAt as Date, row.userId)),
  );
  rows.eventAttendees.forEach((row) =>
    row.status === "ATTENDED"
      ? undefined
      : (row.rsvpAt = later(row.rsvpAt as Date, row.userId)),
  );
  rows.postLikes.forEach(
    (row) => (row.createdAt = later(row.createdAt as Date, row.userId)),
  );
  rows.userFollows.forEach(
    (row) =>
      (row.createdAt = later(
        row.createdAt as Date,
        row.followerId,
        row.followingId,
      )),
  );
  rows.projectFollows.forEach(
    (row) => (row.createdAt = later(row.createdAt as Date, row.userId)),
  );
  rows.guildFollows.forEach(
    (row) => (row.createdAt = later(row.createdAt as Date, row.userId)),
  );
}

/** Row counts by table, in insert order. */
export function countRows(rows: ScenarioRows): Record<string, number> {
  const { anchor, ...tables } = rows;
  void anchor;
  return Object.fromEntries(
    Object.entries(tables).map(([name, list]) => [
      name,
      (list as unknown[]).length,
    ]),
  );
}
