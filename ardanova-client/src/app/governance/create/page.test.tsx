// @vitest-environment jsdom
import { cleanup, render, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

const memberships = vi.hoisted(() => ({
  current: {} as Record<string, unknown>,
}));

vi.mock("~/trpc/react", () => ({
  api: {
    project: { getMyMemberships: { useQuery: () => memberships.current } },
  },
}));

const { default: StartProposalPage } = await import("./page");

afterEach(cleanup);

function answer(overrides: Record<string, unknown>) {
  memberships.current = {
    data: undefined,
    isLoading: false,
    isFetching: false,
    isError: false,
    error: null,
    refetch: vi.fn(),
    ...overrides,
  };
}

describe("/governance/create: choose the project a proposal is for", () => {
  it("lists my projects, each linking to its Proposals tab where a proposal is written", () => {
    answer({
      data: [
        { id: "project-barn", title: "Barn raising", slug: "barn-raising" },
        { id: "project-seeds", title: "Seed library", slug: "seed-library" },
      ],
    });
    render(<StartProposalPage />);

    const list = screen.getByRole("list");
    expect(
      within(list)
        .getAllByRole("link")
        .map((link) => [link.textContent, link.getAttribute("href")]),
    ).toEqual([
      ["Barn raising", "/projects/barn-raising?tab=proposals"],
      ["Seed library", "/projects/seed-library?tab=proposals"],
    ]);
  });

  it("a member with no project is told so and offered Browse projects, not a dead end", () => {
    answer({ data: [] });
    render(<StartProposalPage />);

    expect(
      screen.getByRole("heading", { name: "You are not in a project yet" }),
    ).toBeTruthy();
    expect(
      screen
        .getByRole("link", { name: "Browse projects" })
        .getAttribute("href"),
    ).toBe("/projects");
    expect(screen.queryByRole("list")).toBeNull();
  });
});
