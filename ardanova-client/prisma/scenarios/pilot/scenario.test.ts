import { describe, expect, it } from "vitest";

import { buildScenario, countRows, PILOT_ID_PREFIX } from "./build";
import {
  EVENTS,
  GUILDS,
  PEOPLE,
  PERSON_BY_KEY,
  POSTS,
  PRODUCTS,
  PROJECTS,
  PROPOSALS,
  REFERENCE_TAG_SLUGS,
} from "./scenario";

const anchor = new Date("2026-12-02T09:00:00Z");
const rows = buildScenario(anchor);

/** Every string a person can read in the scenario. */
function allCopy(): string[] {
  const copy: string[] = [];
  for (const person of PEOPLE)
    copy.push(person.name, person.headline, person.bio);
  for (const guild of GUILDS) {
    copy.push(guild.name, guild.description);
    for (const [, title, body] of guild.updates) copy.push(title, body);
    for (const [, , comment] of guild.reviews ?? []) copy.push(comment);
  }
  for (const project of PROJECTS) {
    copy.push(
      project.title,
      project.summary,
      project.problem,
      project.approach,
      project.audience,
      project.outcomes,
      project.timeline,
    );
    for (const [title, detail] of project.milestones) copy.push(title, detail);
    for (const [title, detail] of project.tasks) copy.push(title, detail);
    for (const opportunity of project.opportunities)
      copy.push(
        opportunity.title,
        opportunity.description,
        opportunity.terms,
        ...opportunity.requirements,
      );
    for (const [, title, body] of project.updates) copy.push(title, body);
  }
  for (const event of EVENTS) copy.push(event.title, event.description);
  for (const proposal of PROPOSALS)
    copy.push(proposal.title, proposal.description, ...proposal.options);
  for (const product of PRODUCTS) copy.push(product.name, product.description);
  for (const post of POSTS) copy.push(post.content);
  return copy;
}

describe("the scenario data", () => {
  it("covers all ten industries evenly, with every stage in play", () => {
    const perIndustry = new Map<string, number>();
    for (const project of PROJECTS)
      perIndustry.set(
        project.industry,
        (perIndustry.get(project.industry) ?? 0) + 1,
      );
    expect(PROJECTS).toHaveLength(30);
    expect([...perIndustry.values()]).toEqual(Array(10).fill(3));
    const stages = new Set(PROJECTS.map((project) => project.stage));
    expect([...stages].sort()).toEqual([
      "building",
      "funded",
      "idea",
      "piloting",
      "shipped",
    ]);
    expect(new Set(PROJECTS.map((project) => project.key)).size).toBe(30);
  });

  it("gives each project the depth the brief asks for", () => {
    for (const project of PROJECTS) {
      const label = project.key;
      expect(
        project.milestones.length,
        `${label} milestones`,
      ).toBeGreaterThanOrEqual(3);
      expect(
        project.milestones.length,
        `${label} milestones`,
      ).toBeLessThanOrEqual(6);
      expect(project.tasks.length, `${label} tasks`).toBeGreaterThanOrEqual(6);
      expect(project.tasks.length, `${label} tasks`).toBeLessThanOrEqual(15);
      expect(
        project.opportunities.length,
        `${label} opportunities`,
      ).toBeGreaterThanOrEqual(1);
      expect(
        project.opportunities.length,
        `${label} opportunities`,
      ).toBeLessThanOrEqual(3);
      expect(project.updates.length, `${label} updates`).toBeGreaterThanOrEqual(
        2,
      );
      expect(project.updates.length, `${label} updates`).toBeLessThanOrEqual(5);
      expect(
        new Set(project.tasks.map((task) => task[2])).size,
        `${label} task states`,
      ).toBeGreaterThanOrEqual(3);
      expect(
        project.milestones.some(([, , state]) => state === "d") ||
          project.stage === "idea",
        `${label} has a finished milestone`,
      ).toBe(true);
      for (const task of project.tasks) {
        const milestone = task[7];
        if (milestone !== undefined)
          expect(milestone, `${label} task milestone`).toBeLessThan(
            project.milestones.length,
          );
        expect(task[3], `${label} task hours`).toBeGreaterThan(0);
        expect(task[4].length, `${label} task skills`).toBeGreaterThan(2);
      }
    }
  });

  it("keeps every cross reference resolvable and every date inside the project's life", () => {
    const projectKeys = new Set(PROJECTS.map((project) => project.key));
    for (const project of PROJECTS) {
      expect(PERSON_BY_KEY.has(project.founder), project.key).toBe(true);
      expect(project.members[0][0], `${project.key} first member`).toBe(
        project.founder,
      );
      expect(project.members[0][1]).toBe("FOUNDER");
      for (const [member] of project.members)
        expect(PERSON_BY_KEY.has(member), `${project.key}:${member}`).toBe(
          true,
        );
      const memberKeys = new Set(project.members.map(([member]) => member));
      for (const task of project.tasks)
        if (task[6])
          expect(
            memberKeys.has(task[6]),
            `${project.key} assignee ${task[6]}`,
          ).toBe(true);
      for (const [daysAgo] of project.updates)
        expect(daysAgo).toBeLessThanOrEqual(project.publishedDaysAgo);
      for (const [, , state, offset] of project.milestones) {
        if (state === "d") {
          expect(offset).toBeLessThanOrEqual(0);
          expect(
            -offset,
            `${project.key} finished milestone before publication`,
          ).toBeLessThanOrEqual(project.publishedDaysAgo);
        } else {
          expect(
            offset,
            `${project.key} unfinished milestone in the past`,
          ).toBeGreaterThan(-1);
        }
      }
      if (project.guild)
        expect(GUILDS.some((guild) => guild.key === project.guild)).toBe(true);
    }
    for (const proposal of PROPOSALS) {
      expect(projectKeys.has(proposal.project)).toBe(true);
      const project = PROJECTS.find(
        (candidate) => candidate.key === proposal.project,
      )!;
      const memberKeys = new Set(project.members.map(([member]) => member));
      for (const [voter, choice] of proposal.votes) {
        expect(memberKeys.has(voter), `${proposal.key} voter ${voter}`).toBe(
          true,
        );
        expect(choice).toBeLessThan(proposal.options.length);
      }
    }
    for (const event of EVENTS) {
      expect(PERSON_BY_KEY.has(event.organizer)).toBe(true);
      if (event.project) expect(projectKeys.has(event.project)).toBe(true);
      for (const attendee of event.attendees)
        expect(PERSON_BY_KEY.has(attendee), `${event.key}:${attendee}`).toBe(
          true,
        );
    }
    for (const product of PRODUCTS)
      expect(projectKeys.has(product.project)).toBe(true);
    for (const post of POSTS) {
      expect(PERSON_BY_KEY.has(post.author)).toBe(true);
      if (post.project) expect(projectKeys.has(post.project)).toBe(true);
      for (const liker of post.likedBy ?? [])
        expect(PERSON_BY_KEY.has(liker)).toBe(true);
    }
    for (const guild of GUILDS) {
      expect(PERSON_BY_KEY.has(guild.owner)).toBe(true);
      for (const [member] of guild.members)
        expect(PERSON_BY_KEY.has(member)).toBe(true);
    }
  });

  it("sizes the world as briefed and gives each guild a different owner", () => {
    expect(PEOPLE.length).toBeGreaterThanOrEqual(45);
    expect(PEOPLE.length).toBeLessThanOrEqual(60);
    expect(new Set(PEOPLE.map((person) => person.name)).size).toBe(
      PEOPLE.length,
    );
    expect(new Set(PEOPLE.map((person) => person.key)).size).toBe(
      PEOPLE.length,
    );
    expect(GUILDS.length).toBeGreaterThanOrEqual(6);
    expect(GUILDS.length).toBeLessThanOrEqual(10);
    expect(new Set(GUILDS.map((guild) => guild.owner)).size).toBe(
      GUILDS.length,
    );
    expect(EVENTS.length).toBeGreaterThanOrEqual(8);
    expect(EVENTS.length).toBeLessThanOrEqual(12);
    expect(EVENTS.some((event) => event.startOffsetDays < 0)).toBe(true);
    expect(EVENTS.some((event) => event.startOffsetDays > 0)).toBe(true);
    expect(PROPOSALS.length).toBeGreaterThanOrEqual(6);
    expect(PROPOSALS.length).toBeLessThanOrEqual(10);
    expect(
      new Set(PROPOSALS.map((proposal) => proposal.state)).size,
    ).toBeGreaterThanOrEqual(5);
    expect(PRODUCTS.length).toBeGreaterThanOrEqual(10);
    expect(PRODUCTS.length).toBeLessThanOrEqual(20);
  });

  it("features PlantGeo and Aevani as projects with shop items around them", () => {
    for (const product of ["plantgeo", "aevani"] as const) {
      const projects = PROJECTS.filter(
        (project) => project.product === product,
      );
      expect(projects.length, product).toBeGreaterThanOrEqual(2);
      for (const project of projects) {
        const copy = [project.summary, project.approach]
          .join(" ")
          .toLowerCase();
        expect(copy, project.key).toContain(
          product === "plantgeo" ? "plantgeo" : "aevani",
        );
      }
      const keys = new Set(projects.map((project) => project.key));
      const items = PRODUCTS.filter((item) => keys.has(item.project));
      expect(items.length, `${product} shop items`).toBeGreaterThanOrEqual(3);
    }
  });

  it("classifies each project under its own industry with tags that mean something", () => {
    for (const project of PROJECTS) {
      expect(project.tags, project.key).toContain(project.industry);
      expect(project.tags, project.key).toContain("pilot-demo");
      expect(REFERENCE_TAG_SLUGS.has(project.industry)).toBe(true);
      for (const tag of project.tags)
        expect(tag, `${project.key}:${tag}`).toMatch(
          /^[a-z0-9][a-z0-9_-]{1,39}$/,
        );
      expect(project.categories.length).toBeGreaterThan(0);
    }
    for (const post of POSTS)
      for (const tag of post.tags)
        expect(tag).toMatch(/^[a-z0-9][a-z0-9_-]{1,39}$/);
  });

  it("says nothing a product guideline forbids and repeats no sentence across the scenario", () => {
    const copy = allCopy();
    const forbidden =
      /\b(lorem|ipsum|blockchain|wallet|crypto|gas fee|roi|guaranteed|dividends?|returns on|profit|get rich|moon|invest(?:or|ors|ment|ments|ing)?|tokens?)\b/i;
    for (const text of copy)
      expect(text, text.slice(0, 60)).not.toMatch(forbidden);
    for (const text of copy)
      expect(text, text.slice(0, 60)).not.toMatch(/https?:\/\//);

    const seen = new Map<string, string>();
    for (const text of copy) {
      for (const sentence of text.split(/(?<=[.!?])\s+/)) {
        const normalised = sentence
          .toLowerCase()
          .replace(/[^a-z0-9 ]+/g, "")
          .trim();
        if (normalised.split(" ").length < 7) continue;
        expect(seen.has(normalised), `repeated sentence: ${sentence}`).toBe(
          false,
        );
        seen.set(normalised, sentence);
      }
    }
  });
});

describe("the rows built from it", () => {
  const tables = Object.entries(rows).filter(([name]) => name !== "anchor") as [
    string,
    { id?: string }[],
  ][];

  it("gives every row a pilot id, unique within its table, and never touches qa rows", () => {
    for (const [name, list] of tables) {
      const ids = list
        .map((row) => row.id)
        .filter((id): id is string => id !== undefined);
      expect(ids.length, name).toBe(list.length);
      expect(new Set(ids).size, `${name} ids unique`).toBe(ids.length);
      for (const id of ids) {
        expect(id.startsWith(PILOT_ID_PREFIX), `${name}:${id}`).toBe(true);
        expect(id.startsWith("qa-")).toBe(false);
      }
    }
  });

  it("resolves every foreign key inside the scenario", () => {
    const ids = (name: keyof typeof rows) =>
      new Set((rows[name] as { id: string }[]).map((row) => row.id));
    const users = ids("users");
    const projects = ids("projects");
    const guilds = ids("guilds");
    const milestones = ids("projectMilestones");
    const events = ids("events");
    const proposals = ids("proposals");
    const posts = ids("posts");
    const must = (
      set: Set<string>,
      value: string | null | undefined,
      what: string,
    ) => {
      if (value === null || value === undefined) return;
      expect(set.has(value), `${what} -> ${value}`).toBe(true);
    };
    rows.guilds.forEach((row) => must(users, row.ownerId, "guild.owner"));
    rows.guildMembers.forEach(
      (row) => (
        must(users, row.userId, "guildMember.user"),
        must(guilds, row.guildId, "guildMember.guild")
      ),
    );
    rows.guildUpdates.forEach(
      (row) => (
        must(guilds, row.guildId, "guildUpdate.guild"),
        must(users, row.createdById, "guildUpdate.author")
      ),
    );
    rows.guildReviews.forEach(
      (row) => (
        must(guilds, row.guildId, "review.guild"),
        must(users, row.userId, "review.user")
      ),
    );
    rows.projects.forEach(
      (row) => (
        must(users, row.createdById, "project.creator"),
        must(guilds, row.assignedGuildId, "project.guild")
      ),
    );
    rows.projectMembers.forEach(
      (row) => (
        must(projects, row.projectId, "member.project"),
        must(users, row.userId, "member.user")
      ),
    );
    rows.projectMilestones.forEach((row) =>
      must(projects, row.projectId, "milestone.project"),
    );
    rows.projectTasks.forEach(
      (row) => (
        must(projects, row.projectId, "task.project"),
        must(milestones, row.milestoneId, "task.milestone"),
        must(users, row.assignedToId, "task.assignee")
      ),
    );
    rows.projectUpdates.forEach(
      (row) => (
        must(projects, row.projectId, "update.project"),
        must(users, row.userId, "update.author")
      ),
    );
    rows.tokenConfigs.forEach((row) =>
      must(projects, row.projectId, "config.project"),
    );
    rows.opportunities.forEach(
      (row) => (
        must(projects, row.projectId, "opportunity.project"),
        must(users, row.posterId, "opportunity.poster")
      ),
    );
    rows.events.forEach(
      (row) => (
        must(users, row.organizerId, "event.organizer"),
        must(projects, row.projectId, "event.project"),
        must(guilds, row.guildId, "event.guild")
      ),
    );
    rows.eventAttendees.forEach(
      (row) => (
        must(events, row.eventId, "attendee.event"),
        must(users, row.userId, "attendee.user")
      ),
    );
    rows.proposals.forEach(
      (row) => (
        must(projects, row.projectId, "proposal.project"),
        must(users, row.creatorId, "proposal.creator")
      ),
    );
    rows.votes.forEach(
      (row) => (
        must(proposals, row.proposalId, "vote.proposal"),
        must(users, row.voterId, "vote.voter")
      ),
    );
    rows.products.forEach(
      (row) => (
        must(projects, row.projectId, "product.project"),
        must(users, row.userId, "product.seller")
      ),
    );
    rows.posts.forEach(
      (row) => (
        must(users, row.authorId, "post.author"),
        must(projects, row.projectId, "post.project")
      ),
    );
    rows.postLikes.forEach(
      (row) => (
        must(posts, row.postId, "like.post"),
        must(users, row.userId, "like.user")
      ),
    );
    rows.userFollows.forEach(
      (row) => (
        must(users, row.followerId, "follow.follower"),
        must(users, row.followingId, "follow.following")
      ),
    );
    rows.projectFollows.forEach(
      (row) => (
        must(users, row.userId, "projectFollow.user"),
        must(projects, row.projectId, "projectFollow.project")
      ),
    );
    rows.guildFollows.forEach(
      (row) => (
        must(users, row.userId, "guildFollow.user"),
        must(guilds, row.guildId, "guildFollow.guild")
      ),
    );
    rows.projectTags.forEach((row) =>
      must(projects, row.projectId, "projectTag.project"),
    );
  });

  it("keeps demo members unable to sign in and visibly demo", () => {
    for (const user of rows.users) {
      expect(user.email.endsWith(".test"), user.email).toBe(true);
      expect(user.image).toBeNull();
      expect(user.bio).toContain("Demo account");
      expect(user.emailVerified).toBeUndefined();
      expect(user.isVerified).toBeUndefined();
    }
  });

  it("spreads time over roughly the last 90 days and keeps work inside a project's life", () => {
    const now = anchor.getTime();
    const day = 86_400_000;
    const stamps = [
      ...rows.projects.map((row) => row.publishedAt as Date),
      ...rows.projectUpdates.map((row) => row.createdAt as Date),
      ...rows.users.map((row) => row.createdAt as Date),
    ];
    for (const stamp of stamps) {
      expect(now - stamp.getTime()).toBeLessThan(95 * day);
      expect(stamp.getTime()).toBeLessThanOrEqual(now);
    }
    const publishedById = new Map(
      rows.projects.map((row) => [row.id, (row.publishedAt as Date).getTime()]),
    );
    for (const update of rows.projectUpdates)
      expect(update.createdAt as Date, update.id).toSatisfy(
        (value: Date) =>
          value.getTime() >= publishedById.get(update.projectId)!,
      );
    for (const task of rows.projectTasks) {
      if (task.completedAt) {
        expect(
          (task.completedAt as Date).getTime(),
          task.id,
        ).toBeLessThanOrEqual(now);
        expect(
          (task.completedAt as Date).getTime(),
          task.id,
        ).toBeGreaterThanOrEqual(publishedById.get(task.projectId)! - 3 * day);
      }
    }
    const joins = new Set(
      rows.users.map((row) =>
        Math.floor((row.createdAt as Date).getTime() / (7 * day)),
      ),
    );
    expect(
      joins.size,
      "members join across many different weeks",
    ).toBeGreaterThan(8);
  });

  it("never has a member act before their account exists", () => {
    const created = new Map(
      rows.users.map((user) => [
        user.id as string,
        (user.createdAt as Date).getTime(),
      ]),
    );
    const before = (
      id: string | null | undefined,
      at: unknown,
      what: string,
    ) => {
      if (!id) return;
      expect(created.has(id), `${what}: unknown member ${id}`).toBe(true);
      expect(created.get(id)!, `${what} by ${id}`).toBeLessThanOrEqual(
        (at as Date).getTime(),
      );
    };
    rows.projects.forEach((row) =>
      before(row.createdById, row.createdAt, "project"),
    );
    rows.projectMembers.forEach((row) =>
      before(row.userId, row.joinedAt, "project member"),
    );
    rows.guildMembers.forEach((row) =>
      before(row.userId, row.joinedAt, "guild member"),
    );
    rows.projectUpdates.forEach((row) =>
      before(row.userId, row.createdAt, "update"),
    );
    rows.opportunities.forEach((row) =>
      before(row.posterId, row.createdAt, "opportunity"),
    );
    rows.events.forEach((row) =>
      before(row.organizerId, row.createdAt, "event"),
    );
    rows.eventAttendees.forEach((row) =>
      before(row.userId, row.rsvpAt, "attendee"),
    );
    rows.votes.forEach((row) => before(row.voterId, row.createdAt, "vote"));
    rows.posts.forEach((row) => before(row.authorId, row.createdAt, "post"));
    rows.postLikes.forEach((row) => before(row.userId, row.createdAt, "like"));
    rows.userFollows.forEach(
      (row) => (
        before(row.followerId, row.createdAt, "follow"),
        before(row.followingId, row.createdAt, "followed")
      ),
    );
  });

  it("writes only display-level funding, in a shape no money worker selects", () => {
    expect(rows.tokenConfigs.length).toBeGreaterThan(20);
    for (const config of rows.tokenConfigs) {
      expect(config.status).toBe("PENDING");
      expect(config.assetId).toBeUndefined();
      expect(config.assetDefinitionId).toBeUndefined();
      expect(config.mintTxHash).toBeUndefined();
      expect(config.treasuryReference).toBeUndefined();
      expect(config.treasuryAddress).toBeUndefined();
      expect(config.provisionedAt).toBeUndefined();
      expect(config.fundingDeadlineAt).toBeUndefined();
      expect(config.failedAt).toBeUndefined();
      expect(config.gateStatus).not.toBe("FAILED");
      expect(config.allocatedSupply).toBe(0);
      expect(config.distributedSupply).toBe(0);
      expect(config.unitsDisclosure).toContain("Demo data");
    }
    for (const task of rows.projectTasks) {
      expect(task.escrowStatus).toBe("NONE");
      expect(task.equityReward).toBeUndefined();
    }
    // Every table the seed writes, by name: none of them is a table a money worker reads.
    const money = [
      "payout",
      "settlement",
      "outbox",
      "cashout",
      "fundingintent",
      "tokenallocation",
      "holdopen",
      "releasemandate",
      "investment",
      "wallet",
    ];
    for (const name of Object.keys(countRows(rows))) {
      for (const word of money)
        expect(
          name.toLowerCase().includes(word),
          `${name} looks like a money table`,
        ).toBe(false);
    }
  });

  it("is a pure function of the anchor", () => {
    const again = buildScenario(anchor);
    expect(JSON.stringify(again)).toBe(JSON.stringify(rows));
    const later = buildScenario(new Date(anchor.getTime() + 86_400_000));
    expect(later.projects[0].id).toBe(rows.projects[0].id);
    expect(later.projects[0].publishedAt).not.toEqual(
      rows.projects[0].publishedAt,
    );
  });
});
