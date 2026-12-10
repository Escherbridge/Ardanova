// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  within,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import GovernancePage from "./page";
import { socialPostFor } from "~/lib/feed/list-social-test-support";

const social = vi.hoisted(() => ({
  items: [] as unknown[],
  failing: false,
}));
const state = vi.hoisted(() => ({
  proposals: {} as Record<string, unknown>,
}));

vi.mock("next/navigation", () => ({ usePathname: () => "/governance" }));
vi.mock("next-auth/react", () => ({
  useSession: () => ({
    data: { user: { id: "member-1" } },
    status: "authenticated",
  }),
}));
// Network edge: the tRPC hook. The page's own filter, tab and status logic runs for real.
vi.mock("~/trpc/react", async () => ({
  api: (await import("~/lib/feed/list-social-test-support")).withListSocial(
    { governance: { getAll: { useQuery: () => state.proposals } } },
    social,
  ),
}));

const treasuryProposal = {
  id: "proposal-1",
  title: "Fund the east wall",
  type: "Treasury",
  status: "Active",
  description: "Pay for the frame materials",
  projectId: "project-1",
  project: { id: "project-1", title: "Harbour", slug: "harbour" },
  creatorId: "member-1",
  creator: { id: "member-1", name: "Bea", image: null },
  options: JSON.stringify(["For", "Against"]),
  votesByChoice: { "0": 3, "1": 1 },
  votesCount: 4,
  eligibleMembers: 20,
  votesNeededForQuorum: 10,
  quorum: 50,
  quorumReached: false,
  threshold: 50,
  votingEnd: "2099-01-10T18:00:00Z",
  createdAt: "2026-11-20T10:00:00Z",
};

function loaded(items: unknown[]) {
  return {
    data: { items, totalCount: items.length, totalPages: 1 },
    error: null,
    isLoading: false,
    isPending: false,
    isError: false,
    isFetching: false,
    refetch: vi.fn(),
  };
}

beforeEach(() => {
  state.proposals = loaded([]);
  social.items = [];
  social.failing = false;
});
afterEach(cleanup);

describe("GovernancePage states", () => {
  it("shows a skeleton labelled for proposals while they load", () => {
    state.proposals = {
      data: undefined,
      error: null,
      isLoading: true,
      isPending: true,
      isError: false,
      isFetching: true,
      refetch: vi.fn(),
    };
    render(<GovernancePage />);
    expect(screen.getByRole("status")).toHaveProperty(
      "textContent",
      "Loading proposals",
    );
  });

  it("shows the failure with Try again that refetches, and never the raw error text", () => {
    const refetch = vi.fn();
    state.proposals = {
      data: undefined,
      error: Object.assign(new Error("ballot ledger desync row 91"), {
        data: { code: "INTERNAL_SERVER_ERROR" },
      }),
      isLoading: false,
      isPending: false,
      isError: true,
      isFetching: false,
      refetch,
    };
    render(<GovernancePage />);
    expect(screen.getByRole("alert")).toHaveProperty(
      "textContent",
      expect.stringContaining("Proposals didn't load"),
    );
    expect(document.body.textContent).not.toContain("ballot ledger");
    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    expect(refetch).toHaveBeenCalledTimes(1);
  });

  it("shows the empty state with one action when no proposals exist", () => {
    render(<GovernancePage />);
    const heading = screen.getByRole("heading", { name: "No proposals yet" });
    const emptyState = heading.closest<HTMLElement>("[data-variant]")!;
    expect(
      within(emptyState)
        .getByRole("link", { name: "Browse projects" })
        .getAttribute("href"),
    ).toBe("/projects");
    expect(
      within(emptyState).queryAllByRole("link").length +
        within(emptyState).queryAllByRole("button").length,
    ).toBe(1);
  });

  it("lists a proposal with its open state label and one h1", () => {
    state.proposals = loaded([treasuryProposal]);
    render(<GovernancePage />);
    expect(screen.getByRole("article")).toHaveProperty(
      "textContent",
      expect.stringContaining("Fund the east wall"),
    );
    const openBadge = within(screen.getByRole("article")).getByText("Opened");
    expect(openBadge.getAttribute("data-tone")).toBe("system");
    const headings = screen.getAllByRole("heading", { level: 1 });
    expect(headings).toHaveLength(1);
    expect(headings[0]).toHaveProperty("textContent", "Governance");
  });

  it("gives the page one primary, Start a proposal, that takes a member to choose a project", () => {
    render(<GovernancePage />);
    const start = screen.getByRole("link", { name: "Start a proposal" });
    expect(start.getAttribute("href")).toBe("/governance/create");
    expect(start.className).toContain("bg-primary");
    // The empty state's own action stays secondary, so the screen keeps a single filled primary.
    const browse = screen.getByRole("link", { name: "Browse projects" });
    expect(browse.className).not.toContain("bg-primary");
  });

  it("renders each proposal as the stream's proposal card: Vote and the title go to the same page", () => {
    state.proposals = loaded([treasuryProposal]);
    render(<GovernancePage />);
    const card = screen.getByRole("article");
    expect(card.hasAttribute("data-feed-item-card")).toBe(true);
    const vote = within(card).getByRole("link", { name: "Vote" });
    expect(vote.getAttribute("href")).toMatch(/^\/governance\//);
    expect(
      within(card)
        .getByRole("link", { name: "Fund the east wall" })
        .getAttribute("href"),
    ).toBe(vote.getAttribute("href"));
  });

  it("labels option progress bars for assistive technology", () => {
    state.proposals = loaded([treasuryProposal]);
    render(<GovernancePage />);
    expect(screen.getByRole("progressbar", { name: "For: 75%" })).toBeTruthy();
    expect(
      screen.getByRole("progressbar", { name: "Against: 25%" }),
    ).toBeTruthy();
  });
});

describe("GovernancePage: a row's feed post", () => {
  it("shows the stream card's likes and replies for an object with a post, and none without", () => {
    state.proposals = loaded([treasuryProposal]);
    social.items = [socialPostFor("PROPOSAL", "proposal-1")];
    render(<GovernancePage />);
    const article = screen.getByRole("article");
    expect(article.textContent).toMatch(/3\s*likes/);
    expect(article.textContent).toMatch(/2\s*repl/);
    // The proposal is by the signed-in member, so the card shows the count without a toggle.
    cleanup();

    social.items = [];
    render(<GovernancePage />);
    const bare = screen.getByRole("article");
    expect(bare.textContent).not.toMatch(/\d\s*likes/);
    expect(within(bare).queryByRole("button", { name: /^Like/ })).toBeNull();
  });
});
