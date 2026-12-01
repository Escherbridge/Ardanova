// @vitest-environment jsdom
import { cleanup, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";

import { feedCardFixture } from "~/lib/feed/card-fixture";
import type { FeedKitCard } from "~/lib/feed/types";

import { FeedCard } from "./feed-card";
import { renderWithTrpcEdge } from "./trpc-test-edge";

afterEach(cleanup);

const guild = { id: "guild-g", name: "Timber framers", slug: "timber-framers" };
const project = {
  id: "project-p",
  title: "Barn raising",
  slug: "barn-raising",
  summary: null,
  sectors: [],
};

const objectCard = (
  kind: NonNullable<FeedKitCard["subject"]>["kind"],
  overrides: Partial<FeedKitCard>,
): FeedKitCard =>
  feedCardFixture({
    subject: { kind, id: `${kind.toLowerCase()}-1` },
    bodyIsUserWritten: false,
    activity: { count: 0, latest: [] },
    priority: "normal",
    ...overrides,
  });

/** How many times the card's visible text says `name`. */
const timesSaid = (card: HTMLElement, name: string) =>
  (card.textContent ?? "").split(name).length - 1;

describe("a project or guild card says its own name once", () => {
  it("a guild card names the guild as its title only, even when the reader belongs to it", () => {
    const { container } = renderWithTrpcEdge(
      <FeedCard
        viewerId="user-a"
        card={objectCard("GUILD", {
          postType: "GUILD_FOUNDED",
          title: guild.name,
          project: null,
          guild,
          viewer: { isMember: true, isFollowing: false, canClaim: false },
          reasons: [
            {
              kind: "GuildMember",
              text: "",
              about: "GUILD",
              aboutId: guild.id,
            },
          ],
        })}
      />,
      {},
    );
    const card = container.querySelector<HTMLElement>("article")!;

    expect(timesSaid(card, guild.name)).toBe(1);
    expect(
      within(card).getByRole("heading", { name: guild.name }),
    ).toBeTruthy();
    expect(within(card).getByText("Guild")).toBeTruthy();
    expect(within(card).getByText("You're in this guild")).toBeTruthy();
  });

  it("a guild card shows its description line and member and project counts under the name", () => {
    const { container } = renderWithTrpcEdge(
      <FeedCard
        card={objectCard("GUILD", {
          title: guild.name,
          guild,
          detail: {
            guild: {
              description: "Timber frames for the commons.",
              memberCount: 12,
              projectCount: 1,
            },
          },
        })}
      />,
      {},
    );
    const card = container.querySelector<HTMLElement>("article")!;

    expect(timesSaid(card, guild.name)).toBe(1);
    expect(
      within(card).getByText("Timber frames for the commons."),
    ).toBeTruthy();
    expect(within(card).getByText("12 members · 1 project")).toBeTruthy();
  });

  it("a guild card a reader does not belong to keeps its Follow toggle, without repeating the name", () => {
    const { container } = renderWithTrpcEdge(
      <FeedCard
        viewerId="user-a"
        onToggleFollow={() => undefined}
        card={objectCard("GUILD", {
          postType: "GUILD_FOUNDED",
          title: guild.name,
          project: null,
          guild,
        })}
      />,
      {},
    );
    const card = container.querySelector<HTMLElement>("article")!;

    expect(
      within(card).getByRole("button", { name: `Follow ${guild.name}` }),
    ).toBeTruthy();
    // The toggle's accessible name carries the guild; what is drawn does not.
    expect(timesSaid(card, guild.name)).toBe(1);
  });

  it("a project card names the project as its title only", () => {
    const { container } = renderWithTrpcEdge(
      <FeedCard
        viewerId="user-a"
        card={objectCard("PROJECT", {
          postType: "PROJECT_LAUNCHED",
          title: project.title,
          project,
          viewer: { isMember: true, isFollowing: false, canClaim: false },
          reasons: [
            {
              kind: "ProjectTeam",
              text: "",
              about: "PROJECT",
              aboutId: project.id,
            },
          ],
        })}
      />,
      {},
    );
    const card = container.querySelector<HTMLElement>("article")!;

    expect(timesSaid(card, project.title)).toBe(1);
    expect(within(card).getByText("You're on this project")).toBeTruthy();
  });

  it("a task card still names its project beside the task's own title", () => {
    const { container } = renderWithTrpcEdge(
      <FeedCard
        viewerId="user-a"
        card={objectCard("TASK", {
          postType: "TASK_COMPLETED",
          title: "Frame the roof",
          project,
        })}
      />,
      {},
    );
    const card = container.querySelector<HTMLElement>("article")!;

    expect(
      within(card).getByRole("link", { name: project.title }),
    ).toBeTruthy();
    expect(
      within(card).getByRole("heading", { name: "Frame the roof" }),
    ).toBeTruthy();
  });
});

describe("the card frame's automation hooks", () => {
  it("exposes the subject kind and the visible state, and no post type that contradicts them", () => {
    const { container } = renderWithTrpcEdge(
      <FeedCard
        viewerId="user-a"
        card={objectCard("TASK", {
          // The API labels every task card TASK_COMPLETED whatever its state.
          postType: "TASK_COMPLETED",
          title: "Frame the roof",
          project,
          state: {
            code: "OPEN",
            label: "Open",
            changedAt: new Date().toISOString(),
            actorName: null,
          },
        })}
      />,
      {},
    );
    const card = container.querySelector<HTMLElement>("article")!;

    expect(card.getAttribute("data-subject-kind")).toBe("TASK");
    expect(card.getAttribute("data-state")).toBe("Open");
    expect(card.hasAttribute("data-post-type")).toBe(false);
    expect(screen.getByText("Open")).toBeTruthy();
  });
});
