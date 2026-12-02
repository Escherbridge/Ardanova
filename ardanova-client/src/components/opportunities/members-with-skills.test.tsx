// @vitest-environment jsdom
import { cleanup, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

import { renderWithTrpcEdge } from "~/components/feed/trpc-test-edge";

import { MembersWithSkills } from "./members-with-skills";

let sessionStatus = "authenticated";
vi.mock("next-auth/react", () => ({
  useSession: () => ({ status: sessionStatus }),
}));

afterEach(() => {
  cleanup();
  sessionStatus = "authenticated";
});

const skills = [{ slug: "carpentry", label: "Carpentry" }];

describe("Members with these skills", () => {
  it("lists matches with only public fields, linking to their profiles", async () => {
    const calls: unknown[] = [];
    renderWithTrpcEdge(<MembersWithSkills skills={skills} />, {
      "skill.matchingMembers": (input) => {
        calls.push(input);
        return [
          {
            userId: "user-lee",
            name: "Lee",
            image: null,
            matchedCount: 1,
            requestedCount: 1,
            matchedSkills: ["Carpentry"],
          },
        ];
      },
    });
    const link = await screen.findByRole("link", { name: /Lee/ });
    expect(link.getAttribute("href")).toBe("/dashboard/profile/user-lee");
    expect(calls).toEqual([{ slugs: ["carpentry"], limit: 6 }]);
  });

  it("asks nothing and shows nothing for a signed-out reader", () => {
    sessionStatus = "unauthenticated";
    const calls: unknown[] = [];
    const { container } = renderWithTrpcEdge(
      <MembersWithSkills skills={skills} />,
      {
        "skill.matchingMembers": (input) => {
          calls.push(input);
          return [];
        },
      },
    );
    expect(container.innerHTML).toBe("");
    expect(calls).toEqual([]);
  });
});
