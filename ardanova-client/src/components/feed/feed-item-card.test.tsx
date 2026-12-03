// @vitest-environment jsdom
import { render, screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import { feedCardFixture } from "~/lib/feed/card-fixture";

import { FeedCard } from "./feed-card";
import { FeedItemCard } from "./feed-item-card";

describe("FeedItemCard: the one card list pages and the stream share", () => {
  it.each([
    {
      name: "list page row: title links to the item, action in the footer",
      props: {
        author: { name: "Ada Builder", href: "/dashboard/profile/user-a" },
        title: "Lead carpenter",
        href: "/opportunities/lead",
        action: <a href="/opportunities/lead">Apply</a>,
      },
      titleHref: "/opportunities/lead",
      footerText: "Apply",
    },
    {
      name: "stream row: no title, counters sit left of the action",
      props: {
        author: { name: "Bea Builder" },
        counters: <span>3 likes</span>,
        action: <a href="/tasks/t-1">Open task</a>,
        children: <p>Frame the east wall</p>,
      },
      titleHref: null,
      footerText: "3 likesOpen task",
    },
  ])("$name", ({ props, titleHref, footerText }) => {
    render(<FeedItemCard {...props} />);

    const article = screen.getByRole("article");
    const heading = within(article).queryByRole("heading");
    if (titleHref) {
      expect(
        within(heading!).getByRole("link").getAttribute("href"),
      ).toBe(titleHref);
    } else {
      expect(heading).toBeNull();
    }
    expect(article.querySelector("footer")?.textContent).toBe(footerText);
  });

  it("a stream card is a FeedItemCard: same footer, one primary action, author link to the profile", () => {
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
    expect(article.querySelectorAll("footer [data-primary-action]")).toHaveLength(
      1,
    );
  });
});
