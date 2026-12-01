// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { TRPCClientError } from "@trpc/client";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { renderWithTrpcEdge } from "~/components/feed/trpc-test-edge";

import ProposalsTab from "./proposals-tab";

vi.mock("next-auth/react", () => ({
  useSession: () => ({
    status: "authenticated",
    data: { user: { id: "user-owner" } },
  }),
}));

const proposal = (overrides: Record<string, unknown>) => ({
  id: "proposal-saw",
  projectId: "project-barn",
  creatorId: "user-owner",
  title: "Buy a second saw",
  description: "The first one is worn out.",
  type: "OPERATIONAL",
  status: "ACTIVE",
  options: JSON.stringify(["Yes", "No"]),
  quorum: 50,
  threshold: 66,
  votesCount: 0,
  votingEnd: "2099-01-10T18:00:00Z",
  eligibleMembers: 4,
  votesNeededForQuorum: 2,
  ...overrides,
});

const published = {
  cardId: "card-1",
  outcome: "Created",
  subjectKind: "PROPOSAL",
  subjectId: "proposal-saw",
  audience: "PUBLIC",
};

/** Reads and writes the tab makes; `list` is what the project's proposals are right now. */
function edge(
  list: () => unknown[],
  overrides: Record<string, () => unknown> = {},
) {
  return {
    "project.getProposals": () => list(),
    "project.getVotingEligibility": () => ({
      mayVote: false,
      eligibleMembers: 4,
    }),
    "project.getProposalVotes": () => [],
    "project.publishProposal": () => ({ id: "proposal-saw", status: "ACTIVE" }),
    "feed.publish": () => published,
    ...overrides,
  };
}

const renderTab = (
  handlers: ReturnType<typeof edge>,
  props: { isMember?: boolean } = {},
) =>
  renderWithTrpcEdge(
    <ProposalsTab
      projectId="project-barn"
      isOwner
      isMember={props.isMember ?? true}
      userId="user-owner"
    />,
    handlers,
  );

const callsTo = (calls: { path: string; input: unknown }[], path: string) =>
  calls.filter((call) => call.path === path).map((call) => call.input);

// Radix measures the checkbox with a ResizeObserver, which jsdom lacks.
beforeEach(() => {
  vi.stubGlobal(
    "ResizeObserver",
    class {
      observe = vi.fn();
      unobserve = vi.fn();
      disconnect = vi.fn();
    },
  );
});
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe("Proposals tab and the feed", () => {
  it("publishing a draft also posts it to the feed by default, and the list then shows it live", async () => {
    let status = "DRAFT";
    const { calls } = renderTab(
      edge(() => [proposal({ status })], {
        "project.publishProposal": () => {
          status = "ACTIVE";
          return { id: "proposal-saw", status };
        },
      }),
    );
    expect(
      (
        await screen.findByRole("checkbox", { name: "Post to the feed" })
      ).getAttribute("aria-checked"),
    ).toBe("true");
    // A draft is never offered for sharing.
    expect(screen.queryByRole("button", { name: "Share to feed" })).toBeNull();

    fireEvent.click(screen.getByRole("button", { name: "Publish" }));

    await waitFor(() =>
      expect(callsTo(calls, "feed.publish")).toEqual([
        { subjectKind: "PROPOSAL", subjectId: "proposal-saw" },
      ]),
    );
    // Once settled, the row is the published proposal: no Publish, and a Share to feed instead.
    await screen.findByRole("button", { name: "Share to feed" });
    expect(screen.queryByRole("button", { name: "Publish" })).toBeNull();
  });

  it("unticked, publishes the draft and leaves the feed alone", async () => {
    let status = "DRAFT";
    const { calls } = renderTab(
      edge(() => [proposal({ status })], {
        "project.publishProposal": () => {
          status = "ACTIVE";
          return { id: "proposal-saw", status };
        },
      }),
    );
    fireEvent.click(
      await screen.findByRole("checkbox", { name: "Post to the feed" }),
    );
    fireEvent.click(screen.getByRole("button", { name: "Publish" }));

    await screen.findByRole("button", { name: "Share to feed" });
    expect(callsTo(calls, "project.publishProposal")).toHaveLength(1);
    expect(callsTo(calls, "feed.publish")).toEqual([]);
  });

  it("a failed post keeps the proposal published, says so on its row, and Try again repeats only the post", async () => {
    let status = "DRAFT";
    let attempts = 0;
    const { calls } = renderTab(
      edge(() => [proposal({ status })], {
        "project.publishProposal": () => {
          status = "ACTIVE";
          return { id: "proposal-saw", status };
        },
        "feed.publish": () => {
          attempts += 1;
          if (attempts === 1) throw new TRPCClientError("down");
          return published;
        },
      }),
    );
    fireEvent.click(await screen.findByRole("button", { name: "Publish" }));

    const notice = await screen.findByRole("alert");
    expect(notice.textContent).toContain(
      "Published. It could not be posted to the feed.",
    );
    // The draft's Publish cannot be pressed again while the post is unsettled.
    expect(
      screen.getByRole<HTMLButtonElement>("button", { name: "Publish" })
        .disabled,
    ).toBe(true);

    fireEvent.click(within(notice).getByRole("button", { name: "Try again" }));

    await screen.findByRole("button", { name: "Share to feed" });
    expect(callsTo(calls, "project.publishProposal")).toHaveLength(1);
    expect(callsTo(calls, "feed.publish")).toHaveLength(2);
  });

  it("a published proposal can be shared to the feed with a few words", async () => {
    const { calls } = renderTab(edge(() => [proposal({ status: "PASSED" })]));

    fireEvent.click(
      await screen.findByRole("button", { name: "Share to feed" }),
    );
    fireEvent.change(screen.getByLabelText("Add a note (optional)"), {
      target: { value: "Passed with room to spare" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Share" }));

    await waitFor(() =>
      expect(callsTo(calls, "feed.publish")).toEqual([
        {
          subjectKind: "PROPOSAL",
          subjectId: "proposal-saw",
          content: "Passed with room to spare",
        },
      ]),
    );
    await screen.findByText(/^Posted\. Visible to /);
  });

  it.each(["DRAFT", "CANCELLED"])(
    "never offers a %s proposal for sharing",
    async (status) => {
      renderTab(edge(() => [proposal({ status })]));
      await screen.findByText("Buy a second saw");
      expect(
        screen.queryByRole("button", { name: "Share to feed" }),
      ).toBeNull();
    },
  );

  it("offers a non-member nothing to share", async () => {
    renderTab(
      edge(() => [proposal({ status: "ACTIVE" })]),
      {
        isMember: false,
      },
    );
    await screen.findByText("Buy a second saw");
    expect(screen.queryByRole("button", { name: "Share to feed" })).toBeNull();
  });
});
