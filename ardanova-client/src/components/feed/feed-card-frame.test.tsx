// @vitest-environment jsdom
import { fireEvent, render, screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import { feedCardFixture } from "~/lib/feed/card-fixture";
import type { FeedKitCard } from "~/lib/feed/types";

import { FeedCard } from "./feed-card";
import { renderWithTrpcEdge } from "./trpc-test-edge";

const hoursAgo = (hours: number) =>
  new Date(Date.now() - hours * 3_600_000).toISOString();

type SubjectKind = NonNullable<FeedKitCard["subject"]>["kind"];

const stateOf = (code: string, label: string, actorName?: string) => ({
  code,
  label,
  changedAt: hoursAgo(2),
  actorName: actorName ?? null,
});

/** An object card as the API sends it: subject set, system copy for the body, state when it has one. */
const objectCard = (
  kind: SubjectKind,
  overrides: Partial<FeedKitCard> = {},
): FeedKitCard =>
  feedCardFixture({
    subject: { kind, id: `${kind.toLowerCase()}-1` },
    bodyIsUserWritten: false,
    activity: { count: 0, latest: [] },
    priority: "normal",
    ...overrides,
  });

const legacyAsk = (facts: Partial<FeedKitCard> = {}) =>
  feedCardFixture({
    postType: "HELP_WANTED",
    body: "Framing the east wall Saturday, need two hands",
    task: { id: "task-t", state: "OPEN", assigneeName: null, paid: false },
    ...facts,
  });

const guild = { id: "guild-g", name: "Timber framers", slug: "timber-framers" };

/** The one primary action, after proving there is exactly one. */
function onlyPrimaryAction(container: HTMLElement): HTMLElement {
  const actions = container.querySelectorAll<HTMLElement>(
    "[data-primary-action]",
  );
  expect(actions).toHaveLength(1);
  return actions[0];
}

/** One fixture per subject kind, then the legacy shapes the unified card must still draw. */
const FIXTURES: {
  name: string;
  card: FeedKitCard;
  kindLabel: string;
  action: string;
  stateText: string | null;
}[] = [
  {
    name: "NOTE",
    card: objectCard("NOTE", {
      bodyIsUserWritten: true,
      body: "Framing the east wall Saturday",
    }),
    kindLabel: "Note",
    action: "Reply",
    stateText: null,
  },
  {
    name: "TASK",
    card: objectCard("TASK", {
      postType: "TASK_COMPLETED",
      title: "Frame the east wall",
      body: "A task on this project.",
      state: stateOf("OPEN", "Open"),
    }),
    kindLabel: "Task",
    action: "Open task",
    stateText: "Open",
  },
  {
    name: "PROJECT",
    card: objectCard("PROJECT", {
      postType: "PROJECT_LAUNCHED",
      title: "Barn raising",
      state: stateOf("PUBLISHED", "Published"),
    }),
    kindLabel: "Project",
    action: "Open project",
    stateText: "Published",
  },
  {
    name: "OPPORTUNITY",
    card: objectCard("OPPORTUNITY", {
      postType: "OPPORTUNITY_OPENED",
      title: "Lead carpenter",
      opportunity: { id: "opp-1", title: "Lead carpenter", slug: "lead" },
      state: stateOf("OPEN", "Open"),
    }),
    kindLabel: "Opportunity",
    action: "Apply",
    stateText: "Open",
  },
  {
    name: "EVENT",
    card: objectCard("EVENT", {
      postType: "EVENT_SCHEDULED",
      title: "Raising day",
      event: { id: "evt-1", title: "Raising day", startsAt: hoursAgo(-48) },
      state: stateOf("SCHEDULED", "Scheduled"),
    }),
    kindLabel: "Event",
    action: "RSVP",
    stateText: "Scheduled",
  },
  {
    name: "GUILD",
    card: objectCard("GUILD", {
      postType: "GUILD_FOUNDED",
      title: "Timber framers",
      project: null,
      guild,
      state: stateOf("FOUNDED", "Founded"),
    }),
    kindLabel: "Guild",
    action: "Open guild",
    stateText: "Founded",
  },
  {
    name: "PROPOSAL",
    card: objectCard("PROPOSAL", {
      postType: "PROPOSAL",
      title: "Buy a second nail gun",
      state: stateOf("OPENED", "Opened"),
    }),
    kindLabel: "Proposal",
    action: "Vote",
    stateText: "Opened",
  },
  {
    name: "PRODUCT",
    card: objectCard("PRODUCT", {
      postType: "SHOP_ITEM",
      title: "Barn print",
      state: stateOf("LISTED", "Listed"),
    }),
    kindLabel: "Product",
    action: "View item",
    stateText: "Listed",
  },
  {
    name: "MEMBER",
    card: objectCard("MEMBER", {
      postType: "MEMBER_JOINED",
      title: "Bea Builder",
      body: "Carpenter and barn nerd",
      bodyIsUserWritten: true,
      project: null,
      state: stateOf("JOINED", "Joined"),
    }),
    kindLabel: "Member",
    action: "View profile",
    stateText: "Joined",
  },
  {
    name: "legacy POST (no subject at all)",
    card: feedCardFixture({ postType: "POST" }),
    kindLabel: "Note",
    action: "Reply",
    stateText: null,
  },
  {
    name: "legacy HELP_WANTED",
    card: legacyAsk(),
    kindLabel: "Ask",
    action: "Reply",
    stateText: "Open",
  },
  {
    name: "legacy FUNDING_PROGRESS",
    card: feedCardFixture({
      postType: "FUNDING_PROGRESS",
      bodyIsUserWritten: false,
      funding: { percent: 50 },
    }),
    kindLabel: "Funding",
    action: "Back this",
    stateText: null,
  },
  {
    name: "unknown subject kind",
    card: objectCard("NOTE", {
      subject: { kind: "BARN_DANCE" as SubjectKind, id: "x-1" },
      bodyIsUserWritten: true,
      body: "A kind this client does not know",
    }),
    kindLabel: "Note",
    action: "Reply",
    stateText: null,
  },
];

const META_ORDER = ["avatar", "author", "kind", "time", "subject", "state"];

describe("FeedCard: one frame for every object", () => {
  it.each(FIXTURES)(
    "$name: kind label, at most one state badge, one primary action, the same meta order",
    ({ card, kindLabel, action, stateText }) => {
      const { container } = render(<FeedCard card={card} />);

      const article = screen.getByRole("article");
      expect(
        article.querySelector('[data-meta="kind"]')?.textContent?.trim(),
      ).toBe(kindLabel);

      const badges = article.querySelectorAll("[data-feed-state]");
      expect(badges.length).toBeLessThanOrEqual(1);
      expect(badges[0]?.textContent?.trim() ?? null).toBe(stateText);

      expect(onlyPrimaryAction(container).textContent).toBe(action);

      // The slots present are always in the one fixed order, the badge last.
      const slots = [...article.querySelectorAll<HTMLElement>("[data-meta]")]
        .map((element) => element.dataset.meta ?? "")
        .filter((slot) => META_ORDER.includes(slot));
      expect(slots).toEqual(
        [...slots].sort(
          (a, b) => META_ORDER.indexOf(a) - META_ORDER.indexOf(b),
        ),
      );
      expect(slots.slice(0, 4)).toEqual(["avatar", "author", "kind", "time"]);
    },
  );

  it("an unknown subject kind reads as a note and shows the person's words", () => {
    render(
      <FeedCard
        card={objectCard("NOTE", {
          subject: { kind: "BARN_DANCE" as SubjectKind, id: "x-1" },
          bodyIsUserWritten: true,
          body: "A kind this client does not know",
        })}
      />,
    );
    screen.getByText("A kind this client does not know");
    screen.getByRole("button", { name: "Reply" });
  });

  describe("priority", () => {
    const raisedTask = () =>
      objectCard("TASK", {
        postType: "TASK_COMPLETED",
        title: "Frame the east wall",
        state: stateOf("IN_REVIEW", "In review"),
        priority: "raised",
        reasons: [
          {
            kind: "StateChanged",
            text: "Now in review",
            about: "TASK",
            aboutId: "task-1",
          },
        ],
      });

    it("a raised card has the red rule, says Updated in its name, and names the move", () => {
      render(<FeedCard card={raisedTask()} />);
      const article = screen.getByRole("article", { name: /Updated/ });
      expect(article.getAttribute("data-priority")).toBe("raised");
      expect(article.className).toContain("border-l-primary");
      screen.getByText("Moved to In review · 2h");
    });

    it("a normal card has no rule and no Updated", () => {
      render(<FeedCard card={{ ...raisedTask(), priority: "normal" }} />);
      const article = screen.getByRole("article");
      expect(article.getAttribute("data-priority")).toBeNull();
      expect(article.className).not.toContain("border-l-primary");
      expect(screen.queryByRole("article", { name: /Updated/ })).toBeNull();
    });
  });

  describe("task cards", () => {
    it("a TASK_COMPLETED row whose state is OPEN does not read as completed", () => {
      render(
        <FeedCard
          card={objectCard("TASK", {
            postType: "TASK_COMPLETED",
            title: "Frame the east wall",
            body: "Finished a piece of work.",
            state: stateOf("OPEN", "Open"),
          })}
        />,
      );
      const article = screen.getByRole("article");
      expect(article.querySelector("[data-feed-state]")?.textContent).toBe(
        "Open",
      );
      expect(article.textContent).not.toMatch(/completed|finished|done/i);
      expect(screen.queryByRole("link", { name: "Open board" })).toBeNull();
      expect(
        screen.getByRole("link", { name: "Open task" }).getAttribute("href"),
      ).toBe("/tasks/task-1");
    });

    it("a completed task reads as done from its state, with who finished it", () => {
      render(
        <FeedCard
          card={objectCard("TASK", {
            postType: "TASK_COMPLETED",
            title: "Frame the east wall",
            state: stateOf("COMPLETED", "Completed", "Ana"),
            activity: {
              count: 1,
              latest: [
                {
                  kind: "STATE",
                  state: "COMPLETED",
                  actorName: "Ana",
                  occurredAt: hoursAgo(2),
                  text: null,
                },
              ],
            },
          })}
        />,
      );
      expect(
        screen.getByRole("article").querySelector("[data-feed-state]")
          ?.textContent,
      ).toBe("Completed");
      screen.getByText("Ana completed this");
    });

    it("a task asking for help shows the ask, and Pick up task when this reader can claim it", () => {
      const asking = objectCard("TASK", {
        postType: "TASK_COMPLETED",
        title: "Frame the east wall",
        state: stateOf("OPEN", "Open"),
        task: { id: "task-9", state: "OPEN", assigneeName: null, paid: true },
        activity: {
          count: 1,
          latest: [
            {
              kind: "HELP_REQUESTED",
              state: null,
              actorName: "Bea",
              occurredAt: hoursAgo(3),
              text: null,
            },
          ],
        },
      });
      const claimable = render(
        <FeedCard
          card={{
            ...asking,
            viewer: { isMember: true, isFollowing: false, canClaim: true },
          }}
        />,
      );
      const article = screen.getByRole("article");
      expect(article.querySelector("[data-feed-state]")?.textContent).toBe(
        "Help requested",
      );
      within(article).getByText(/Bea asked for help/);
      within(article).getByText("Paid");
      // The ask is said once: in the body, not again in the activity strip.
      expect(within(article).getAllByText(/asked for help/)).toHaveLength(1);
      expect(
        screen.getByRole("link", { name: "Pick up task" }).getAttribute("href"),
      ).toBe("/tasks/task-9");
      claimable.unmount();

      render(<FeedCard card={asking} />);
      expect(screen.queryByRole("link", { name: "Pick up task" })).toBeNull();
      screen.getByRole("link", { name: "Open task" });
    });

    it("a legacy HELP_WANTED row still renders its ask, chip, rule and Pick up task", () => {
      renderWithTrpcEdge(
        <FeedCard
          viewerId="user-a"
          card={legacyAsk({
            viewer: { isMember: true, isFollowing: false, canClaim: true },
          })}
        />,
        {},
      );
      const article = screen.getByRole("article");
      expect(article.className).toContain("border-l-primary");
      expect(article.querySelector("[data-feed-state]")?.textContent).toBe(
        "Open",
      );
      screen.getByRole("link", { name: "Pick up task" });
      screen.getByRole("link", { name: "Message Bea Builder" });
    });
  });

  describe("activity lines", () => {
    const entry = (
      kind: string,
      state: string | null,
      hours: number,
      actorName: string | null,
    ) => ({
      kind,
      state,
      actorName,
      occurredAt: hoursAgo(hours),
      text: null,
    });
    const linesOf = () =>
      within(screen.getByRole("list", { name: "Recent activity" }))
        .getAllByRole("listitem")
        .map((item) => item.textContent);

    it("names the actor when the contract does, and never invents one when it does not", () => {
      render(
        <FeedCard
          card={objectCard("TASK", {
            title: "Frame the east wall",
            state: stateOf("COMPLETED", "Completed"),
            activity: {
              count: 2,
              latest: [
                entry("STATE", "COMPLETED", 2, null),
                entry("STATE", "CLAIMED", 30, "Ana"),
              ],
            },
          })}
        />,
      );
      expect(linesOf()).toEqual([
        "Completed · 2h",
        "Ana picked this up · yesterday",
      ]);
    });

    it("reads funding marks in plain words and collapses a week of joiners into one line", () => {
      render(
        <FeedCard
          card={objectCard("PROJECT", {
            title: "Barn raising",
            state: stateOf("PUBLISHED", "Published"),
            activity: {
              count: 5,
              latest: [
                entry("MEMBER_JOINED", "JOINED", 5, "Cy"),
                entry("MEMBER_JOINED", "JOINED", 20, "Di"),
                entry("FUNDING", "FUNDING_50", 30, null),
              ],
            },
          })}
        />,
      );
      expect(linesOf()).toEqual([
        "2 members joined this week · 5h",
        "Funding passed 50% · yesterday",
      ]);
      // The funding mark comes from the same activity: a percentage, never an amount.
      expect(
        screen
          .getByRole("progressbar", { name: "Funded" })
          .getAttribute("aria-valuenow"),
      ).toBe("50");
    });
  });

  describe("primary action by object", () => {
    it.each([
      {
        name: "a passed proposal opens, it does not ask for a vote",
        card: objectCard("PROPOSAL", {
          title: "Buy a nail gun",
          state: stateOf("PASSED", "Passed"),
        }),
        label: "Open",
        href: "/governance/proposal-1",
      },
      {
        name: "an open proposal asks for a vote",
        card: objectCard("PROPOSAL", {
          title: "Buy a nail gun",
          state: stateOf("OPENED", "Opened"),
        }),
        label: "Vote",
        href: "/governance/proposal-1",
      },
      {
        name: "a filled role is viewed, not applied to",
        card: objectCard("OPPORTUNITY", {
          title: "Lead carpenter",
          opportunity: { id: "opp-1", title: "Lead carpenter", slug: "lead" },
          state: stateOf("FILLED", "Filled"),
        }),
        label: "View role",
        href: "/opportunities/lead",
      },
      {
        name: "an ended event is viewed, not RSVPed to",
        card: objectCard("EVENT", {
          title: "Raising day",
          event: { id: "evt-1", title: "Raising day", startsAt: hoursAgo(50) },
          state: stateOf("ENDED", "Ended"),
        }),
        label: "View event",
        href: "/events/event-1",
      },
      {
        name: "a product links to its own page under its project",
        card: objectCard("PRODUCT", { title: "Barn print" }),
        label: "View item",
        href: "/projects/barn-raising/shop/product-1",
      },
    ])("$name", ({ card, label, href }) => {
      render(<FeedCard card={card} />);
      expect(
        screen.getByRole("link", { name: label }).getAttribute("href"),
      ).toBe(href);
    });

    it("a new member who introduced themselves is greeted in place; otherwise, or on your own card, you view their profile", () => {
      const intro = objectCard("MEMBER", {
        postType: "MEMBER_JOINED",
        title: "Bea Builder",
        project: null,
        activity: {
          count: 1,
          latest: [
            {
              kind: "SHARED",
              state: null,
              actorName: "Bea Builder",
              occurredAt: hoursAgo(1),
              text: "Hi, I frame barns and want to learn solar.",
            },
          ],
        },
      });
      const greeted = renderWithTrpcEdge(
        <FeedCard card={intro} viewerId="user-a" />,
        { "post.getComments": () => [] },
      );
      // Their introduction is on the card once: as the body, not again in the activity strip.
      expect(
        screen.getAllByText("Hi, I frame barns and want to learn solar."),
      ).toHaveLength(1);
      fireEvent.click(screen.getByRole("button", { name: "Say hello" }));
      expect(
        screen
          .getByRole("textbox", { name: "Reply" })
          .getAttribute("placeholder"),
      ).toBe("Say hello");
      greeted.unmount();

      const own = renderWithTrpcEdge(
        <FeedCard card={intro} viewerId="user-b" />,
        {},
      );
      screen.getByRole("link", { name: "View profile" });
      own.unmount();

      renderWithTrpcEdge(
        <FeedCard
          card={{ ...intro, activity: { count: 0, latest: [] } }}
          viewerId="user-a"
        />,
        {},
      );
      expect(
        screen.getByRole("link", { name: "View profile" }).getAttribute("href"),
      ).toBe("/dashboard/profile/member-1");
      expect(screen.queryByRole("button", { name: "Say hello" })).toBeNull();
    });
  });
});
