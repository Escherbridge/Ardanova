// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

const { projectStatus, publish } = vi.hoisted(() => ({
  projectStatus: { current: "DRAFT" },
  publish: vi.fn(),
}));

vi.mock("next/navigation", () => ({ useRouter: () => ({ refresh: vi.fn() }) }));
vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));
vi.mock("~/trpc/react", () => {
  const idleMutation = () => ({ mutate: vi.fn(), isPending: false });
  return {
    api: {
      useUtils: () => ({
        opportunity: { getById: { invalidate: vi.fn() } },
        project: { getById: { invalidate: vi.fn() } },
      }),
      opportunity: {
        getById: {
          useQuery: () => ({
            data: { status: "OPEN", projectId: "project-1" },
          }),
        },
        update: { useMutation: idleMutation },
        close: { useMutation: idleMutation },
      },
      project: {
        getById: {
          useQuery: () => ({ data: { status: projectStatus.current } }),
        },
        publish: { useMutation: () => ({ mutate: publish, isPending: false }) },
      },
    },
  };
});

import { OpportunityStatusControl } from "./opportunity-status-control";

afterEach(() => {
  cleanup();
  vi.clearAllMocks();
});

describe("role posted from a draft project", () => {
  it("says the role is hidden and offers to publish the project", () => {
    projectStatus.current = "DRAFT";
    render(<OpportunityStatusControl opportunityId="role-1" />);

    expect(screen.getByTestId("opportunity-status-copy").textContent).toMatch(
      /Hidden until the project is published/,
    );
    fireEvent.click(screen.getByRole("button", { name: "Publish project" }));
    expect(publish).toHaveBeenCalledWith({ id: "project-1" });
  });

  it("keeps the normal open-for-applications copy once the project is public", () => {
    projectStatus.current = "PUBLISHED";
    render(<OpportunityStatusControl opportunityId="role-1" />);

    expect(screen.getByTestId("opportunity-status-copy").textContent).toMatch(
      /anyone who can see this role can apply/,
    );
    expect(
      screen.queryByRole("button", { name: "Publish project" }),
    ).toBeNull();
  });
});
