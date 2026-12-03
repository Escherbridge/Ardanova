// @vitest-environment jsdom
import { render, screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import { feedCardFixture } from "~/lib/feed/card-fixture";
import {
  eventCard,
  guildCard,
  opportunityCard,
  projectCard,
  proposalCard,
} from "~/lib/feed/list-cards";

import { FeedCard } from "./feed-card";

const PERSON = { id: "user-a", name: "Ada Builder" };
const WHEN = new Date("2099-01-10T03:00:00Z");

/** One mapped list row per kind: what the list pages render, through the same FeedCard the stream uses. */
const LIST_ROWS = [
  {
    kind: "Proposal",
    card: proposalCard({
      id: "prop-1",
      title: "Buy a second nail gun",
      description: "For the east wall",
      status: "Active",
      createdAt: WHEN,
      votingEnds: WHEN,
      creator: PERSON,
      project: { id: "p1", name: "Barn raising", slug: "barn-raising" },
    }),
    state: "Opened",
    action: "Vote",
    href: "/governance/prop-1",
  },
  {
    kind: "Guild",
    card: guildCard({
      id: "g1",
      name: "Timber framers",
      slug: "timber-framers",
      description: "We frame",
      logo: null,
      createdAt: WHEN.toISOString(),
      membersCount: 4,
      projectsCount: 2,
    }),
    state: null,
    action: "Open guild",
    href: "/guilds/timber-framers",
  },
  {
    kind: "Event",
    card: eventCard({
      id: "e1",
      title: "Raising day",
      description: "Bring gloves",
      startsAt: WHEN,
      endsAt: new Date(WHEN.getTime() + 7_200_000),
      location: "The old mill",
      state: "scheduled",
      organizer: { name: "Ada Builder", avatar: "" },
    }),
    state: "Scheduled",
    action: "RSVP",
    href: "/events/e1",
  },
  {
    kind: "Opportunity",
    card: opportunityCard({
      id: "o1",
      slug: "lead-carpenter",
      title: "Lead carpenter",
      description: "Frame the barn",
      status: "OPEN",
      createdAt: WHEN.toISOString(),
      role: "Freelance",
      poster: PERSON,
    }),
    state: "Open",
    action: "Apply",
    href: "/opportunities/lead-carpenter",
  },
  {
    kind: "Project",
    card: projectCard({
      id: "pr1",
      slug: "barn-raising",
      title: "Barn raising",
      status: "PUBLISHED",
      createdAt: WHEN.toISOString(),
      problemStatement: "No barn for the commons",
      fundingPercent: 40,
      creator: PERSON,
    }),
    state: "Published",
    action: "Open project",
    href: "/projects/barn-raising",
  },
];

describe("one card: the same FeedCard draws a list row and a stream card", () => {
  it.each(LIST_ROWS)(
    "$kind row: kind label, state, and the title and action share one link target",
    ({ kind, card, state, action, href }) => {
      render(<FeedCard card={card} listing={{}} />);

      const article = screen.getByRole("article");
      expect(
        article.querySelector('[data-meta="kind"]')?.textContent?.trim(),
      ).toBe(kind);
      expect(
        article.querySelector("[data-feed-state]")?.textContent?.trim() ?? null,
      ).toBe(state);
      const primary = article.querySelector<HTMLElement>(
        "[data-primary-action]",
      )!;
      expect(primary.textContent).toBe(action);
      expect(primary.getAttribute("href")).toBe(href);
      expect(
        within(article)
          .getByRole("heading")
          .querySelector("a")
          ?.getAttribute("href"),
      ).toBe(href);
      // A row is not a post: no like or reply to send to a post that does not exist.
      expect(
        within(article).queryByRole("button", { name: /like/i }),
      ).toBeNull();
    },
  );

  it("a stream card is the same shell: footer, one primary action, author link to the profile", () => {
    const card = feedCardFixture({
      author: { id: "user-a", name: "Ada Builder", image: null },
      body: "Framing the east wall Saturday",
    });
    const { container } = render(<FeedCard card={card} />);

    const article = container.querySelector("article")!;
    expect(article.hasAttribute("data-feed-item-card")).toBe(true);
    expect(
      within(article)
        .getByRole("link", { name: "Ada Builder" })
        .getAttribute("href"),
    ).toBe("/dashboard/profile/user-a");
    expect(
      article.querySelectorAll("footer [data-primary-action]"),
    ).toHaveLength(1);
  });
});
