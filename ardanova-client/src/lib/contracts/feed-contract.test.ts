import { describe, expect, it } from "vitest";

import { feedNewSinceSchema, feedPageSchema } from "./feed-contract";

/** A .NET FeedCardDto as GET /api/feed serialises it (camelCase), before the fields each case changes. */
const apiCard = {
  id: "post-1",
  postType: "POST",
  sourceType: null,
  occurredAt: "2026-11-01T12:00:00Z",
  author: { id: "user-b", name: "Bea", image: null },
  title: null,
  body: "Framing the east wall Saturday, need two hands #carpentry",
  bodyIsUserWritten: true,
  hashtags: ["carpentry"],
  project: {
    id: "project-p",
    title: "Barn raising",
    slug: "barn-raising",
    summary: null,
    sectors: ["CONSTRUCTION"],
  },
  guild: null,
  opportunity: null,
  event: null,
  funding: null,
  thread: null,
  counters: { likes: 0, replies: 0, shares: 0 },
  viewer: { isMember: true, isFollowing: false, canClaim: false },
  isDiscovery: false,
  reasons: [],
  task: null,
};

const firstCard = (card: Record<string, unknown>) =>
  feedPageSchema.parse({ items: [card], nextCursor: null }).items[0];

describe("feed API contract", () => {
  // feedCardSchema is a plain z.object, which strips keys it does not list: these fail if a field is dropped.
  it("keeps a HELP_WANTED card's task facts and the viewer's claim through the parse", () => {
    const ask = {
      ...apiCard,
      postType: "HELP_WANTED",
      viewer: { isMember: true, isFollowing: false, canClaim: true },
      task: {
        id: "task-t",
        state: "PICKED_UP",
        assigneeName: "Ada",
        paid: true,
      },
    };

    const card = firstCard(ask);

    expect(card?.task).toEqual({
      id: "task-t",
      state: "PICKED_UP",
      assigneeName: "Ada",
      paid: true,
    });
    expect(card?.viewer.canClaim).toBe(true);
  });

  it("keeps the opportunity slug the Apply link resolves by", () => {
    const opening = {
      ...apiCard,
      postType: "OPPORTUNITY_OPENED",
      opportunity: {
        id: "opp-1",
        title: "Lead carpenter",
        slug: "lead-carpenter",
      },
    };

    expect(firstCard(opening)?.opportunity).toEqual(opening.opportunity);
  });

  it("still reads a card from an API without the phase 3 fields, and a task state it does not know yet", () => {
    const older: Record<string, unknown> = {
      ...apiCard,
      opportunity: { id: "opp-1", title: "Lead carpenter" },
    };
    Reflect.deleteProperty(older, "task");
    const newerState = {
      ...apiCard,
      task: {
        id: "task-t",
        state: "UNDER_REVIEW",
        assigneeName: null,
        paid: false,
      },
    };

    expect(firstCard(older)?.opportunity).toEqual({
      id: "opp-1",
      title: "Lead carpenter",
    });
    expect(firstCard(older)?.task).toBeUndefined();
    expect(firstCard(newerState)?.task?.state).toBe("UNDER_REVIEW");
  });

  describe("unified feed fields", () => {
    const newShape = {
      ...apiCard,
      postType: "TASK_COMPLETED",
      subject: { kind: "TASK", id: "task-t" },
      state: {
        code: "IN_REVIEW",
        label: "In review",
        changedAt: "2026-12-01T09:30:00Z",
        actorName: "Ada",
      },
      activity: {
        count: 4,
        latest: [
          {
            kind: "REVIEW",
            state: "IN_REVIEW",
            actorName: "Ada",
            occurredAt: "2026-12-01T09:30:00Z",
            text: null,
          },
        ],
      },
      priority: "raised",
      reasons: [
        {
          kind: "StateChanged",
          text: "Now in review",
          about: null,
          aboutId: "IN_REVIEW",
        },
      ],
    };

    it("keeps subject, state, activity, priority and the StateChanged reason from a new API", () => {
      const card = firstCard(newShape);

      expect(card?.subject).toEqual({ kind: "TASK", id: "task-t" });
      expect(card?.state).toEqual(newShape.state);
      expect(card?.activity?.count).toBe(4);
      expect(card?.activity?.latest[0]?.actorName).toBe("Ada");
      expect(card?.priority).toBe("raised");
      expect(card?.reasons[0]?.kind).toBe("StateChanged");
    });

    it("reads an old-shape payload with none of them, without failing", () => {
      const card = firstCard(apiCard);

      expect(card?.subject).toBeUndefined();
      expect(card?.state).toBeUndefined();
      expect(card?.activity).toBeUndefined();
      expect(card?.priority).toBeUndefined();
    });

    it("reads a subject kind or priority a newer API added as the safe fallback, not a parse failure", () => {
      const card = firstCard({
        ...newShape,
        subject: { kind: "HOLOGRAM", id: "x-1" },
        priority: "urgent",
      });

      expect(card?.subject).toEqual({ kind: "NOTE", id: "x-1" });
      expect(card?.priority).toBe("normal");
    });

    it("keeps per-kind detail, tag labels and the asker of a folded help request", () => {
      const card = firstCard({
        ...newShape,
        subject: { kind: "PRODUCT", id: "product-1" },
        detail: {
          product: { priceLabel: "$120", category: "Furniture" },
          event: {
            startsAt: "2026-12-05T10:00:00Z",
            endsAt: "2026-12-05T12:00:00Z",
            location: null,
          },
        },
        tags: [{ slug: "carpentry", label: "Carpentry", kind: "SKILL" }],
        task: {
          id: "task-t",
          state: "OPEN",
          assigneeName: null,
          paid: false,
          askedBy: { id: "user-f", name: "Fern" },
        },
      });

      expect(card?.detail?.product).toEqual({
        priceLabel: "$120",
        category: "Furniture",
      });
      expect(card?.detail?.event?.startsAt).toBe("2026-12-05T10:00:00Z");
      expect(card?.tags).toEqual([
        { slug: "carpentry", label: "Carpentry", kind: "SKILL" },
      ]);
      expect(card?.task?.askedBy).toEqual({ id: "user-f", name: "Fern" });
    });

    it("reads a guild card's detail, and an older API's guild card without it", () => {
      const withDetail = firstCard({
        ...newShape,
        subject: { kind: "GUILD", id: "guild-g" },
        detail: {
          guild: {
            description: "Timber frames for the commons.",
            memberCount: 12,
            projectCount: 3,
          },
        },
      });
      expect(withDetail?.detail?.guild).toEqual({
        description: "Timber frames for the commons.",
        memberCount: 12,
        projectCount: 3,
      });

      const withoutDetail = firstCard({
        ...newShape,
        subject: { kind: "GUILD", id: "guild-g" },
      });
      expect(withoutDetail?.subject).toEqual({ kind: "GUILD", id: "guild-g" });
      expect(withoutDetail?.detail).toBeUndefined();
    });

    it("reads a card from an API without detail, tags or askedBy", () => {
      const card = firstCard({ ...newShape, task: { id: "t", state: "OPEN" } });

      expect(card?.detail).toBeUndefined();
      expect(card?.tags).toBeUndefined();
      expect(card?.task?.askedBy).toBeUndefined();
    });

    it("omits the actor of a state or event the API did not name", () => {
      const card = firstCard({
        ...newShape,
        state: { ...newShape.state, actorName: undefined },
        activity: { count: 0, latest: [] },
      });

      expect(card?.state?.actorName).toBeUndefined();
      expect(card?.activity).toEqual({ count: 0, latest: [] });
    });
  });

  it("keeps the pinned asOf of a page, and reads a page without one", () => {
    const page = { items: [], nextCursor: null };

    expect(
      feedPageSchema.parse({ ...page, asOf: "2026-12-01T17:00:00Z" }).asOf,
    ).toBe("2026-12-01T17:00:00Z");
    expect(feedPageSchema.parse(page).asOf).toBeUndefined();
  });

  it("reads the new-since count and its cap", () => {
    expect(feedNewSinceSchema.parse({ count: 99, capped: true })).toEqual({
      count: 99,
      capped: true,
    });
    expect(
      feedNewSinceSchema.safeParse({ count: -1, capped: false }).success,
    ).toBe(false);
  });
});
