// @vitest-environment jsdom
import Link from "next/link";
import { cleanup, render, screen, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";

import { feedCardFixture } from "~/lib/feed/card-fixture";
import {
  eventCard,
  guildCard,
  marketCard,
  noteCard,
  opportunityCard,
  personCard,
  projectCard,
  proposalCard,
  taskCard,
  withSocial,
} from "~/lib/feed/list-cards";
import type { FeedSocial } from "~/lib/contracts/feed-contract";
import type { FeedKitCard } from "~/lib/feed/types";

import { FeedCard } from "./feed-card";

vi.mock("~/trpc/react", () => ({
  api: {
    useUtils: () => ({ event: {} }),
    event: {
      getRegisteredEvents: {
        useQuery: () => ({ data: [], isError: false, isPending: false }),
      },
      register: { useMutation: () => ({ mutate: () => undefined }) },
      unregister: { useMutation: () => ({ mutate: () => undefined }) },
    },
    post: {
      like: { useMutation: () => ({ mutate: () => undefined }) },
      unlike: { useMutation: () => ({ mutate: () => undefined }) },
    },
  },
}));

const PERSON = { id: "user-a", name: "Ada Builder" };
const WHEN = new Date("2099-01-10T03:00:00Z");
const END = new Date(WHEN.getTime() + 7_200_000);
const state = (code: string, label: string) => ({
  code,
  label,
  changedAt: WHEN.toISOString(),
  actorName: null,
});
const streamCard = (overrides: Partial<FeedKitCard>) =>
  feedCardFixture({
    author: { ...PERSON, image: null },
    bodyIsUserWritten: true,
    project: null,
    ...overrides,
  });

/** The same object twice: as a list page maps its row, and as the API sends it to the stream. */
const PAIRS: {
  kind: string;
  list: FeedKitCard;
  stream: FeedKitCard;
  action: string;
  href: string;
}[] = [
  {
    kind: "Proposal",
    list: proposalCard({
      id: "prop-1",
      title: "Buy a second nail gun",
      description: "For the east wall",
      status: "Active",
      createdAt: WHEN,
      votingEnds: END,
      creator: PERSON,
      project: { id: "p1", name: "Barn raising", slug: "barn-raising" },
    }),
    stream: streamCard({
      postType: "PROPOSAL",
      subject: { kind: "PROPOSAL", id: "prop-1" },
      title: "Buy a second nail gun",
      body: "For the east wall",
      state: state("OPENED", "Opened"),
      detail: { proposal: { closesAt: END.toISOString(), outcome: null } },
    }),
    action: "Vote",
    href: "/governance/prop-1",
  },
  {
    kind: "Guild",
    list: guildCard({
      id: "g1",
      name: "Timber framers",
      slug: "timber-framers",
      description: "We frame",
      logo: null,
      createdAt: WHEN.toISOString(),
      membersCount: 4,
      projectsCount: 2,
    }),
    stream: streamCard({
      postType: "GUILD_FOUNDED",
      subject: { kind: "GUILD", id: "g1" },
      title: "Timber framers",
      bodyIsUserWritten: false,
      guild: { id: "g1", name: "Timber framers", slug: "timber-framers" },
      detail: {
        guild: { description: "We frame", memberCount: 4, projectCount: 2 },
      },
    }),
    action: "Open guild",
    href: "/guilds/timber-framers",
  },
  {
    kind: "Event",
    list: eventCard({
      id: "e1",
      title: "Raising day",
      description: "Bring gloves",
      startsAt: WHEN,
      endsAt: END,
      location: "The old mill",
      state: "scheduled",
      organizer: { name: "Ada Builder", avatar: "" },
    }),
    stream: streamCard({
      postType: "EVENT_SCHEDULED",
      subject: { kind: "EVENT", id: "e1" },
      title: "Raising day",
      body: "Bring gloves",
      event: { id: "e1", title: "Raising day", startsAt: WHEN.toISOString() },
      state: state("SCHEDULED", "Scheduled"),
      detail: {
        event: {
          startsAt: WHEN.toISOString(),
          endsAt: END.toISOString(),
          location: "The old mill",
        },
      },
    }),
    action: "RSVP",
    href: "/events/e1",
  },
  {
    kind: "Opportunity",
    list: opportunityCard({
      id: "o1",
      slug: "lead-carpenter",
      title: "Lead carpenter",
      description: "Frame the barn",
      status: "OPEN",
      createdAt: WHEN.toISOString(),
      poster: PERSON,
    }),
    stream: streamCard({
      postType: "OPPORTUNITY_OPENED",
      subject: { kind: "OPPORTUNITY", id: "o1" },
      title: "Lead carpenter",
      body: "Frame the barn",
      opportunity: {
        id: "o1",
        title: "Lead carpenter",
        slug: "lead-carpenter",
      },
      state: state("OPEN", "Open"),
      detail: {
        opportunity: { role: null, keyRequirement: null, status: "OPEN" },
      },
    }),
    action: "Apply",
    href: "/opportunities/lead-carpenter",
  },
  {
    kind: "Project",
    list: projectCard({
      id: "pr1",
      slug: "barn-raising",
      title: "Barn raising",
      status: "PUBLISHED",
      createdAt: WHEN.toISOString(),
      problemStatement: "No barn for the commons",
      fundingPercent: 40,
      creator: PERSON,
    }),
    stream: streamCard({
      postType: "PROJECT_LAUNCHED",
      subject: { kind: "PROJECT", id: "pr1" },
      title: "Barn raising",
      bodyIsUserWritten: false,
      project: {
        id: "pr1",
        title: "Barn raising",
        slug: "barn-raising",
        summary: null,
        sectors: [],
      },
      funding: { percent: 40 },
      state: state("PUBLISHED", "Published"),
      detail: {
        project: { problem: "No barn for the commons", stage: "PUBLISHED" },
      },
    }),
    action: "Open project",
    href: "/projects/barn-raising",
  },
  {
    kind: "Task",
    list: taskCard({
      id: "t1",
      title: "Frame the roof",
      description: "East side first",
      status: "TODO",
      assignee: PERSON,
      createdAt: WHEN,
    }),
    stream: streamCard({
      postType: "TASK_COMPLETED",
      subject: { kind: "TASK", id: "t1" },
      title: "Frame the roof",
      body: "East side first",
      state: state("OPEN", "To do"),
    }),
    action: "Open task",
    href: "/tasks/t1",
  },
  {
    kind: "Member",
    list: personCard({
      id: "m1",
      name: "Ada Builder",
      bio: "Builds community batteries",
      location: "Flagstaff, AZ",
      verified: true,
      createdAt: WHEN,
    }),
    stream: streamCard({
      postType: "MEMBER_JOINED",
      subject: { kind: "MEMBER", id: "m1" },
      author: { id: "m1", name: "Ada Builder", image: null },
      body: "Builds community batteries",
      state: state("VERIFIED", "Verified"),
      detail: { member: { headline: "Flagstaff, AZ" } },
    }),
    action: "View profile",
    href: "/dashboard/profile/m1",
  },
];

/** What a reader sees: kind, state, heading and its target, the body's facts, the one action. */
function seen(article: HTMLElement) {
  const body = document.getElementById(
    article.getAttribute("aria-describedby") ?? "",
  );
  const primary = article.querySelector<HTMLElement>("[data-primary-action]");
  return {
    kind: article.querySelector('[data-meta="kind"]')?.textContent?.trim(),
    state: article.querySelector("[data-feed-state]")?.textContent?.trim(),
    heading: within(article).getByRole("heading").textContent,
    headingHref: within(article)
      .getByRole("heading")
      .querySelector("a")
      ?.getAttribute("href"),
    body: body?.textContent,
    action: primary?.textContent,
    actionHref: primary?.getAttribute("href"),
  };
}

describe("one object, one card: a list row reads the same as its stream card", () => {
  it.each(PAIRS)(
    "$kind: same kind, state, heading, link target, facts and primary action",
    ({ list, stream, action, href }) => {
      render(<FeedCard card={list} listing={{}} />);
      const onList = seen(screen.getByRole("article"));
      cleanup();
      render(<FeedCard card={stream} />);
      const inStream = seen(screen.getByRole("article"));

      expect(onList).toEqual(inStream);
      expect(onList.action).toBe(action);
      expect(onList.actionHref).toBe(href);
      expect(onList.headingHref).toBe(href);
    },
  );
});

describe("a row is not a post", () => {
  it("the like toggle is on the stream card for a signed-in reader and absent on the list row", () => {
    const [{ stream, list }] = PAIRS;

    render(<FeedCard card={stream} viewerId="viewer-b" />);
    expect(screen.getByRole("button", { name: /like/i })).toBeTruthy();
    cleanup();

    render(<FeedCard card={list} viewerId="viewer-b" listing={{}} />);
    expect(screen.queryByRole("button", { name: /like/i })).toBeNull();
  });

  it("a signed-in reader registers for an event in place, on the list row and on the stream card alike", () => {
    const event = PAIRS.find((pair) => pair.kind === "Event")!;
    for (const [card, listing] of [
      [event.list, {}],
      [event.stream, undefined],
    ] as const) {
      render(<FeedCard card={card} viewerId="viewer-b" listing={listing} />);
      const article = screen.getByRole("article");
      const primary = article.querySelectorAll("[data-primary-action]");
      expect(primary).toHaveLength(1);
      expect(primary[0]?.textContent).toBe("Register");
      expect(primary[0]?.tagName).toBe("BUTTON");
      cleanup();
    }
  });

  it("a guild row shows its avatar without repeating the name as an author", () => {
    const guild = PAIRS.find((pair) => pair.kind === "Guild")!;
    render(<FeedCard card={guild.list} listing={{ hideAuthorName: true }} />);
    const article = screen.getByRole("article");
    expect(article.querySelector('[data-meta="author"]')).toBeNull();
    expect(article.querySelector('[data-meta="avatar"]')).not.toBeNull();
    expect(screen.getAllByText("Timber framers")).toHaveLength(1);
  });

  it("tags on a list row are the stream's tag links", () => {
    render(
      <FeedCard
        card={projectCard({
          id: "pr1",
          slug: "barn-raising",
          title: "Barn raising",
          status: "PUBLISHED",
          createdAt: WHEN.toISOString(),
          problemStatement: "No barn",
          fundingPercent: null,
          tags: ["Timber Frame", "off grid"],
          creator: PERSON,
        })}
        listing={{}}
      />,
    );
    expect(
      screen
        .getAllByRole("link")
        .map((link) => link.getAttribute("href"))
        .filter((href) => href?.startsWith("/tag/")),
    ).toEqual(["/tag/timber-frame", "/tag/off-grid"]);
  });
});

describe("a list row with its feed post shows the stream card's social controls", () => {
  const BARN = {
    id: "pj-barn",
    title: "Barn raising",
    slug: "barn-raising",
    summary: null,
    sectors: [],
  };
  const activity = {
    count: 1,
    latest: [
      {
        kind: "SHARED",
        state: null,
        actorName: "Bo",
        occurredAt: WHEN.toISOString(),
        text: "Moved to Saturday",
      },
    ],
  };
  const counters = { likes: 3, replies: 2, shares: 0 };
  const viewer = { isMember: false, isFollowing: true, canClaim: false };

  /** The post the API would return for this pair's object; objects that hang off a project name it for Follow. */
  const socialFor = (pair: (typeof PAIRS)[number]): FeedSocial => ({
    subjectKind: pair.stream.subject!.kind,
    subjectId: pair.stream.subject!.id,
    postId: `post-${pair.kind}`,
    counters,
    viewer,
    activity,
    project: ["Event", "Opportunity", "Task"].includes(pair.kind) ? BARN : null,
    guild: null,
  });

  /** What the social layer draws: like toggle, counts, activity lines, Follow state. */
  function socialSeen(article: HTMLElement) {
    return {
      like: within(article).queryByRole("button", { name: /^like/i }) !== null,
      counts: article.textContent?.match(/3\s*likes?|2\s*repl(?:y|ies)/gi),
      activity: article.querySelector('[aria-label="Recent activity"]')
        ?.textContent,
      follow: within(article)
        .queryByRole("button", { name: /^(follow|following)\b/i })
        ?.getAttribute("aria-label"),
    };
  }

  it.each(PAIRS)(
    "$kind: likes, replies, activity and Follow match the stream card",
    (pair) => {
      const social = socialFor(pair);
      const row = withSocial(pair.list, social);
      const post = {
        ...pair.stream,
        id: social.postId,
        counters,
        viewer,
        activity,
        project: pair.list.project ?? social.project,
      };

      render(
        <FeedCard
          card={row}
          postBacked
          listing={{}}
          viewerId="viewer-b"
          onToggleFollow={() => undefined}
        />,
      );
      const rowArticle = screen.getByRole("article");
      const onList = socialSeen(rowArticle);
      // Still exactly one primary action, and every control is named.
      expect(rowArticle.querySelectorAll("[data-primary-action]")).toHaveLength(
        1,
      );
      for (const control of within(rowArticle).getAllByRole("button")) {
        expect(
          (
            control.getAttribute("aria-label") ??
            control.textContent ??
            ""
          ).trim(),
        ).not.toBe("");
      }
      cleanup();
      render(
        <FeedCard
          card={post}
          viewerId="viewer-b"
          onToggleFollow={() => undefined}
        />,
      );
      const inStream = socialSeen(screen.getByRole("article"));

      expect(onList.like).toBe(true);
      expect(onList.counts).toHaveLength(2);
      if (pair.kind !== "Member") {
        expect(onList.follow).toMatch(/^Following /);
      }
      expect(onList).toEqual(inStream);
    },
  );

  it("a row whose object has no post shows no like, counts or Follow", () => {
    for (const { list } of PAIRS) {
      render(
        <FeedCard
          card={withSocial(list, undefined)}
          listing={{}}
          viewerId="viewer-b"
        />,
      );
      const seenOnRow = socialSeen(screen.getByRole("article"));
      expect(seenOnRow.like).toBe(false);
      expect(seenOnRow.counts).toBeNull();
      expect(seenOnRow.follow).toBeUndefined();
      cleanup();
    }
  });
});

describe("list rows with no feed action of their own", () => {
  it("a note page supplies Read note as the one primary action, and the title links to it", () => {
    render(
      <FeedCard
        card={noteCard({
          slug: "ownership",
          title: "Notes on ownership",
          description: "Who holds what",
          publishedAt: "2026-11-29",
          author: "Escherbridge",
        })}
        listing={{
          authorHref: null,
          titleHref: "/notes/ownership",
          action: (
            <Link href="/notes/ownership" data-primary-action="">
              Read note
            </Link>
          ),
        }}
      />,
    );
    const article = screen.getByRole("article");
    expect(article.querySelectorAll("[data-primary-action]")).toHaveLength(1);
    expect(
      within(article)
        .getByRole("heading")
        .querySelector("a")
        ?.getAttribute("href"),
    ).toBe("/notes/ownership");
    expect(article.querySelector('[data-meta="kind"]')?.textContent).toBe(
      "Note",
    );
    // The publisher is a name, not a profile link.
    expect(article.querySelector('[data-meta="author"]')?.tagName).toBe("SPAN");
  });

  it("a market row opens the funding tab, shows no time when nothing was recorded, and keeps one action", () => {
    cleanup();
    render(
      <FeedCard
        card={marketCard({
          id: "pr1",
          name: "Barn raising",
          slug: "barn-raising",
          stage: "SEEKING_SUPPORT",
          categories: ["Construction"],
          fundingPercent: 50,
          lastActivityAt: null,
        })}
        density="compact"
        listing={{
          hideAuthorName: true,
          hideTime: true,
          titleHref: "/projects/barn-raising?tab=funding",
        }}
      />,
    );
    const article = screen.getByRole("article");
    expect(article.getAttribute("data-density")).toBe("compact");
    expect(article.querySelector('[data-meta="time"]')).toBeNull();
    expect(article.querySelectorAll("[data-primary-action]")).toHaveLength(1);
    expect(
      within(article)
        .getByRole("heading")
        .querySelector("a")
        ?.getAttribute("href"),
    ).toBe("/projects/barn-raising?tab=funding");
    expect(screen.getByRole("progressbar", { name: "Funded" })).toBeTruthy();
  });
});
