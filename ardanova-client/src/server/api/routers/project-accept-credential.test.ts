import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("server-only", () => ({}));

const { currentSession, world, apiClient } = vi.hoisted(() => {
  /** The slice of the .NET API this flow touches: one project, one pending applicant, credentials by user. */
  const world = {
    credentials: new Map<string, { status: string }>(),
    members: [] as { userId: string; role: string }[],
    grantFails: false,
  };
  const apiClient = {
    projects: {
      getById: vi.fn(async () => ({
        status: 200,
        data: { id: "project-1", createdById: "organiser" },
      })),
      getMembers: vi.fn(async () => ({ status: 200, data: world.members })),
      getApplicationById: vi.fn(async () => ({
        status: 200,
        data: { id: "app-1", projectId: "project-1", userId: "applicant" },
      })),
      reviewApplication: vi.fn(async () => {
        world.members.push({ userId: "applicant", role: "CONTRIBUTOR" });
        return { status: 200, data: { id: "app-1", status: "ACCEPTED" } };
      }),
      getProposalById: vi.fn(async () => ({
        status: 200,
        data: { id: "proposal-1", projectId: "project-1" },
      })),
      castVote: vi.fn(async () => ({ status: 200, data: { id: "vote-1" } })),
    },
    membershipCredentials: {
      getByProjectAndUser: vi.fn(async (_project: string, userId: string) => {
        const credential = world.credentials.get(userId);
        return credential
          ? { status: 200, data: credential }
          : { status: 404, error: "not found" };
      }),
    },
    post: vi.fn(async (path: string) => {
      if (world.grantFails) return { status: 500, error: "boom" };
      world.credentials.set(path.split("/user/")[1], { status: "ACTIVE" });
      return { status: 201, data: { status: "ACTIVE" } };
    }),
  };
  return { currentSession: vi.fn<() => Promise<unknown>>(), world, apiClient };
});

vi.mock("~/server/auth", () => ({ auth: currentSession }));
vi.mock("~/lib/api", () => ({ apiClient }));

import { createCallerFactory, createTRPCContext } from "~/server/api/trpc";
import { projectRouter } from "./project";

async function callerFor(userId: string) {
  currentSession.mockResolvedValue({
    expires: "2099-01-01T00:00:00Z",
    user: { id: userId, role: "INDIVIDUAL" },
  });
  return createCallerFactory(projectRouter)(
    await createTRPCContext({ headers: new Headers() }),
  );
}

const accept = {
  projectId: "project-1",
  applicationId: "app-1",
  status: "ACCEPTED",
} as const;
const vote = {
  projectId: "project-1",
  proposalId: "proposal-1",
  choice: 1,
};

describe("accepting an applicant", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    world.credentials.clear();
    world.members.length = 0;
    world.grantFails = false;
  });

  it("lets the accepted applicant vote without a separate manual grant", async () => {
    await expect(
      (await callerFor("applicant")).castVote(vote),
    ).rejects.toMatchObject({ code: "FORBIDDEN" });

    await (await callerFor("organiser")).reviewApplication(accept);

    await (await callerFor("applicant")).castVote(vote);
    expect(apiClient.projects.castVote).toHaveBeenCalledTimes(1);
  });

  it("does not issue a second credential when one already exists", async () => {
    world.credentials.set("applicant", { status: "ACTIVE" });
    await (await callerFor("organiser")).reviewApplication(accept);
    expect(apiClient.post).not.toHaveBeenCalled();
  });

  it("keeps the acceptance when the grant fails, leaving the manual grant", async () => {
    world.grantFails = true;
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    await expect(
      (await callerFor("organiser")).reviewApplication(accept),
    ).resolves.toMatchObject({ status: "ACCEPTED" });
    expect(world.credentials.has("applicant")).toBe(false);
    await expect(
      (await callerFor("applicant")).castVote(vote),
    ).rejects.toMatchObject({ code: "FORBIDDEN" });
  });

  it("issues nothing when the application is rejected", async () => {
    await (
      await callerFor("organiser")
    ).reviewApplication({ ...accept, status: "REJECTED" });
    expect(apiClient.post).not.toHaveBeenCalled();
  });
});
