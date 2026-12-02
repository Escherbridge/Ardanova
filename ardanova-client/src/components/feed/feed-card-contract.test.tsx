// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";

import { feedCardFixture } from "~/lib/feed/card-fixture";
import type { FeedKitCard } from "~/lib/feed/types";

import { FeedCard } from "./feed-card";
import { renderWithTrpcEdge } from "./trpc-test-edge";

afterEach(cleanup);

const hoursAgo = (hours: number) =>
  new Date(Date.now() - hours * 3_600_000).toISOString();

type SubjectKind = NonNullable<FeedKitCard["subject"]>["kind"];

/** An object card the way the API sends it now: subject set, system copy, no state unless a case adds one. */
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

describe("FeedCard reads the final contract's detail", () => {
  it.each([
    {
      name: "a product shows its price label and category",
      card: objectCard("PRODUCT", {
        title: "Barn print",
        detail: { product: { priceLabel: "$12.50", category: "FURNITURE" } },
      }),
      visible: ["Barn print", "$12.50", "Furniture"],
    },
    {
      name: "a job post shows its role and key requirement",
      card: objectCard("OPPORTUNITY", {
        title: "Help raise the barn",
        detail: {
          opportunity: {
            role: "Lead carpenter",
            keyRequirement: "Timber framing",
            status: "OPEN",
          },
        },
      }),
      visible: ["Lead carpenter", "Needs Timber framing"],
    },
    {
      name: "an event shows where it is",
      card: objectCard("EVENT", {
        title: "Raising day",
        detail: {
          event: {
            startsAt: "2099-01-10T18:00:00Z",
            endsAt: "2099-01-10T20:00:00Z",
            location: "Workshop Hall",
          },
        },
      }),
      visible: ["Raising day", "Workshop Hall"],
    },
    {
      name: "a member shows their headline",
      card: objectCard("MEMBER", {
        postType: "MEMBER_JOINED",
        detail: { member: { headline: "Timber framer, 12 years" } },
      }),
      visible: ["Joined ArdaNova", "Timber framer, 12 years"],
    },
    {
      name: "a project shows its problem and its stage",
      card: objectCard("PROJECT", {
        title: "Barn raising",
        detail: {
          project: {
            problem: "The commons has nowhere dry to meet.",
            stage: "SEEKING_SUPPORT",
          },
        },
      }),
      visible: ["The commons has nowhere dry to meet.", "Seeking support"],
    },
  ])("$name", ({ card, visible }) => {
    render(<FeedCard card={card} />);
    for (const text of visible) screen.getByText(text);
  });

  it("an event card names when it starts and ends", () => {
    render(
      <FeedCard
        card={objectCard("EVENT", {
          title: "Raising day",
          detail: {
            event: {
              startsAt: "2099-01-10T18:00:00Z",
              endsAt: "2099-01-10T20:00:00Z",
              location: null,
            },
          },
        })}
      />,
    );
    const times = Array.from(document.querySelectorAll("time")).map((time) =>
      time.getAttribute("datetime"),
    );
    expect(times).toContain("2099-01-10T18:00:00Z");
    expect(times).toContain("2099-01-10T20:00:00Z");
  });

  it("an open proposal says when voting closes; a decided one says it closed and how it ended", () => {
    const { unmount } = render(
      <FeedCard
        card={objectCard("PROPOSAL", {
          title: "Buy a second saw",
          detail: { proposal: { closesAt: "2099-01-10T18:00:00Z" } },
        })}
      />,
    );
    screen.getByText(/^Closes/);
    expect(screen.queryByText(/Outcome/)).toBeNull();
    unmount();

    render(
      <FeedCard
        card={objectCard("PROPOSAL", {
          title: "Buy a second saw",
          detail: {
            proposal: { closesAt: "2099-01-10T18:00:00Z", outcome: "PASSED" },
          },
        })}
      />,
    );
    screen.getByText(/^Closed/);
    screen.getByText("Outcome: Passed");
  });

  it("a job post with no state badge falls back to the detail's status, and with one does not say it twice", () => {
    const detail = {
      opportunity: { role: "Lead carpenter", status: "OPEN" },
    };
    const { unmount } = render(
      <FeedCard card={objectCard("OPPORTUNITY", { title: "Barn", detail })} />,
    );
    screen.getByText("Open");
    unmount();

    render(
      <FeedCard
        card={objectCard("OPPORTUNITY", {
          title: "Barn",
          detail,
          state: {
            code: "OPEN",
            label: "Open",
            changedAt: hoursAgo(2),
          },
        })}
      />,
    );
    expect(screen.getAllByText("Open")).toHaveLength(1);
  });

  it("a card with no detail still draws from its title", () => {
    render(<FeedCard card={objectCard("PRODUCT", { title: "Barn print" })} />);
    screen.getByText("Barn print");
    expect(screen.queryByText("$12.50")).toBeNull();
  });
});

describe("FeedCard activity strip", () => {
  it("shows a member's shared words with their name, clamped", () => {
    render(
      <FeedCard
        card={objectCard("PROJECT", {
          title: "Barn raising",
          activity: {
            count: 1,
            latest: [
              {
                kind: "SHARED",
                state: null,
                actorName: "Ada Lovelace",
                occurredAt: hoursAgo(1),
                text: "Come and see the frame go up on Saturday morning.",
              },
            ],
          },
        })}
      />,
    );
    const strip = screen.getByRole("list", { name: "Recent activity" });
    const line = within(strip).getByText(
      "Ada Lovelace: Come and see the frame go up on Saturday morning.",
    );
    expect(line.className).toContain("line-clamp-2");
  });

  it("shows words without a name when the actor is not visible to this reader", () => {
    render(
      <FeedCard
        card={objectCard("PROJECT", {
          title: "Barn raising",
          activity: {
            count: 1,
            latest: [
              {
                kind: "SHARED",
                occurredAt: hoursAgo(1),
                text: "See you Saturday.",
              },
            ],
          },
        })}
      />,
    );
    screen.getByText("See you Saturday.");
  });
});

describe("FeedCard tags", () => {
  it("shows the Tag table's label when it has one and the raw hashtag when it has none", () => {
    render(
      <FeedCard
        card={objectCard("PROJECT", {
          title: "Barn raising",
          hashtags: ["carpentry", "barnraising"],
          tags: [{ slug: "carpentry", label: "Carpentry", kind: "SKILL" }],
        })}
      />,
    );
    const tags = screen.getByRole("list", { name: "Tags" });
    expect(
      within(tags)
        .getByRole("link", { name: "Carpentry" })
        .getAttribute("href"),
    ).toBe("/tag/carpentry");
    within(tags).getByRole("link", { name: "#barnraising" });
    expect(within(tags).queryByRole("link", { name: "#carpentry" })).toBeNull();
  });

  it("an older API with no tags at all keeps every raw hashtag", () => {
    render(
      <FeedCard
        card={objectCard("PROJECT", {
          title: "Barn raising",
          hashtags: ["carpentry"],
        })}
      />,
    );
    screen.getByRole("link", { name: "#carpentry" });
  });
});

describe("FeedCard Message on a folded help request", () => {
  const foldedAsk = (task: Partial<NonNullable<FeedKitCard["task"]>> = {}) =>
    objectCard("TASK", {
      title: "Frame the east wall",
      author: { id: "user-poster", name: "Pat Poster", image: null },
      task: {
        id: "task-1",
        state: "OPEN",
        assigneeName: null,
        askedBy: { id: "user-maya", name: "Maya Asker" },
        ...task,
      },
      activity: {
        count: 1,
        latest: [
          {
            kind: "HELP_REQUESTED",
            actorName: "Maya Asker",
            occurredAt: hoursAgo(3),
            text: "Need two hands Saturday",
          },
        ],
      },
    });

  it("messages the asker named in task.askedBy, not the card's author", () => {
    renderWithTrpcEdge(
      <FeedCard card={foldedAsk()} viewerId="user-reader" />,
      {},
    );
    expect(
      screen
        .getByRole("link", { name: "Message Maya Asker" })
        .getAttribute("href"),
    ).toBe("/chats?with=user-maya");
  });

  it.each([
    { name: "your own ask", viewerId: "user-maya", card: foldedAsk() },
    { name: "a signed-out reader", viewerId: null, card: foldedAsk() },
    {
      name: "an asker whose profile this reader cannot see",
      viewerId: "user-reader",
      card: foldedAsk({ askedBy: null }),
    },
    {
      name: "a finished task",
      viewerId: "user-reader",
      card: foldedAsk({ state: "DONE" }),
    },
  ])("offers no Message on $name", ({ card, viewerId }) => {
    renderWithTrpcEdge(<FeedCard card={card} viewerId={viewerId} />, {});
    expect(screen.queryByRole("link", { name: /^Message/ })).toBeNull();
  });
});

describe("FeedCard Remove my note", () => {
  const withWords = (actorName: string) =>
    objectCard("PROJECT", {
      id: "card-barn",
      title: "Barn raising",
      activity: {
        count: 1,
        latest: [
          {
            kind: "SHARED",
            actorName,
            occurredAt: hoursAgo(1),
            text: "Come and see it.",
          },
        ],
      },
    });

  it("withdraws the reader's own words from the card and then goes away", async () => {
    const { calls } = renderWithTrpcEdge(
      <FeedCard
        card={withWords("Ada Lovelace")}
        viewerId="user-ada"
        viewerName="Ada Lovelace"
      />,
      {
        "feed.withdrawWords": () => ({ withdrawn: 1 }),
        "feed.getPage": () => ({ items: [], nextCursor: null }),
      },
    );

    fireEvent.click(screen.getByRole("button", { name: "Remove my note" }));

    await waitFor(() =>
      expect(
        screen.queryByRole("button", { name: "Remove my note" }),
      ).toBeNull(),
    );
    expect(calls.filter((call) => call.path === "feed.withdrawWords")).toEqual([
      { path: "feed.withdrawWords", input: { cardId: "card-barn" } },
    ]);
  });

  it("is not offered on someone else's words, to a signed-out reader, or without a name to compare", () => {
    const view = (viewerId: string | null, viewerName: string | null) =>
      renderWithTrpcEdge(
        <FeedCard
          card={withWords("Grace Hopper")}
          viewerId={viewerId}
          viewerName={viewerName}
        />,
        {},
      );
    view("user-ada", "Ada Lovelace");
    expect(screen.queryByRole("button", { name: "Remove my note" })).toBeNull();
    cleanup();
    view(null, "Grace Hopper");
    expect(screen.queryByRole("button", { name: "Remove my note" })).toBeNull();
    cleanup();
    view("user-ada", null);
    expect(screen.queryByRole("button", { name: "Remove my note" })).toBeNull();
  });
});

describe("FeedCard Remove my introduction", () => {
  const joined = (memberId: string) =>
    objectCard("MEMBER", {
      id: "card-joined",
      postType: "MEMBER_JOINED",
      subject: { kind: "MEMBER", id: memberId },
      activity: {
        count: 1,
        latest: [
          {
            kind: "INTRODUCED",
            actorName: "Ada Lovelace",
            occurredAt: hoursAgo(1),
            text: "I build timber frames.",
          },
        ],
      },
    });

  it("clears the member's own introduction through feed.withdrawWords and then goes away", async () => {
    const { calls } = renderWithTrpcEdge(
      <FeedCard card={joined("user-ada")} viewerId="user-ada" />,
      {
        "feed.withdrawWords": () => ({ withdrawn: 1 }),
        "feed.getPage": () => ({ items: [], nextCursor: null }),
      },
    );

    fireEvent.click(
      screen.getByRole("button", { name: "Remove my introduction" }),
    );

    await waitFor(() =>
      expect(
        screen.queryByRole("button", { name: "Remove my introduction" }),
      ).toBeNull(),
    );
    expect(calls.filter((call) => call.path === "feed.withdrawWords")).toEqual([
      { path: "feed.withdrawWords", input: { cardId: "card-joined" } },
    ]);
  });

  it("is offered only on the reader's own member card", () => {
    renderWithTrpcEdge(
      <FeedCard card={joined("user-grace")} viewerId="user-ada" />,
      {},
    );
    expect(
      screen.queryByRole("button", { name: "Remove my introduction" }),
    ).toBeNull();
  });
});
