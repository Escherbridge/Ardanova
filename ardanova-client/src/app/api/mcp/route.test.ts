import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("server-only", () => ({}));

const mocks = vi.hoisted(() => ({
  authenticateAgentToken: vi.fn(),
  postFindMany: vi.fn(),
  notificationFindMany: vi.fn(),
  notificationCount: vi.fn(),
  notificationUpdateMany: vi.fn(),
  notificationFindFirst: vi.fn(),
  userFindUnique: vi.fn(),
  projectFindMany: vi.fn(),
}));

vi.mock("~/server/agent-tokens", () => ({
  authenticateAgentToken: mocks.authenticateAgentToken,
}));

vi.mock("~/server/db", () => ({
  db: {
    post: { findMany: mocks.postFindMany },
    notification: {
      findMany: mocks.notificationFindMany,
      count: mocks.notificationCount,
      updateMany: mocks.notificationUpdateMany,
      findFirst: mocks.notificationFindFirst,
    },
    user: { findUnique: mocks.userFindUnique },
    project: { findMany: mocks.projectFindMany },
  },
}));

import { GET, POST } from "./route";

describe("/api/mcp route", () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it("rejects unauthenticated GET and POST with 401 WWW-Authenticate Bearer", async () => {
    mocks.authenticateAgentToken.mockResolvedValue(null);

    const getRes = await GET(new Request("https://ardanova.com/api/mcp"));
    expect(getRes.status).toBe(401);
    expect(getRes.headers.get("WWW-Authenticate")).toContain("Bearer");

    const postRes = await POST(
      new Request("https://ardanova.com/api/mcp", {
        method: "POST",
        body: JSON.stringify({ jsonrpc: "2.0", id: 1, method: "initialize" }),
      }),
    );
    expect(postRes.status).toBe(401);
  });

  it("handles initialize, enforces scopes on tools/call, and wraps untrusted text on crawl_feed", async () => {
    mocks.authenticateAgentToken.mockResolvedValue({
      tokenId: "tok-1",
      userId: "user-1",
      scopes: ["feed:read"],
    });
    mocks.postFindMany.mockResolvedValue([
      {
        id: "post-1",
        type: "POST",
        title: "Open Ecosystem",
        content: "Public feed body",
        hashtags: ["ecology"],
        likesCount: 3,
        commentsCount: 1,
        sharesCount: 0,
        createdAt: new Date("2026-12-11T15:00:00Z"),
        author: { id: "u2", name: "Alice", image: null },
        project: null,
      },
    ]);

    const initRes = await POST(
      new Request("https://ardanova.com/api/mcp", {
        method: "POST",
        headers: { Authorization: "Bearer ard_agent_test" },
        body: JSON.stringify({ jsonrpc: "2.0", id: 1, method: "initialize" }),
      }),
    );
    expect(initRes.status).toBe(200);
    const initJson = (await initRes.json()) as {
      result: { serverInfo: { name: string } };
    };
    expect(initJson.result.serverInfo.name).toBe("ardanova");

    // Feed crawl succeeds with feed:read
    const feedRes = await POST(
      new Request("https://ardanova.com/api/mcp", {
        method: "POST",
        headers: { Authorization: "Bearer ard_agent_test" },
        body: JSON.stringify({
          jsonrpc: "2.0",
          id: 2,
          method: "tools/call",
          params: { name: "crawl_feed", arguments: { limit: 100 } },
        }),
      }),
    );
    expect(feedRes.status).toBe(200);
    const feedJson = (await feedRes.json()) as {
      result: { isError: boolean; content: Array<{ text: string }> };
    };
    expect(feedJson.result.isError).toBe(false);
    const parsedFeed = JSON.parse(feedJson.result.content[0]?.text ?? "{}") as {
      count: number;
      items: Array<{ untrusted_server_text: { title: string } }>;
    };
    expect(parsedFeed.count).toBe(1);
    expect(parsedFeed.items[0]?.untrusted_server_text.title).toBe(
      "Open Ecosystem",
    );
    expect(mocks.postFindMany).toHaveBeenCalledWith(
      expect.objectContaining({ take: 51 }),
    );

    // Notification read refused without notifications:read scope
    const deniedRes = await POST(
      new Request("https://ardanova.com/api/mcp", {
        method: "POST",
        headers: { Authorization: "Bearer ard_agent_test" },
        body: JSON.stringify({
          jsonrpc: "2.0",
          id: 3,
          method: "tools/call",
          params: { name: "list_my_notifications", arguments: {} },
        }),
      }),
    );
    const deniedJson = (await deniedRes.json()) as {
      result: { isError: boolean; content: Array<{ text: string }> };
    };
    expect(deniedJson.result.isError).toBe(true);
    expect(deniedJson.result.content[0]?.text).toContain("notifications:read");
  });

  it("rejects non-object JSON payloads with -32600 (400) and oversize bodies with 413", async () => {
    mocks.authenticateAgentToken.mockResolvedValue({
      tokenId: "tok-1",
      userId: "user-1",
      scopes: ["feed:read"],
    });

    const nullRes = await POST(
      new Request("https://ardanova.com/api/mcp", {
        method: "POST",
        headers: { Authorization: "Bearer ard_agent_test" },
        body: "null",
      }),
    );
    expect(nullRes.status).toBe(400);
    const nullJson = (await nullRes.json()) as { error: { code: number } };
    expect(nullJson.error.code).toBe(-32600);

    const bigBody = "a".repeat(260 * 1024);
    const bigRes = await POST(
      new Request("https://ardanova.com/api/mcp", {
        method: "POST",
        headers: { Authorization: "Bearer ard_agent_test" },
        body: bigBody,
      }),
    );
    expect(bigRes.status).toBe(413);
  });

  it("executes list_my_notifications, mark_notification_read, get_my_profile, and list_my_projects", async () => {
    mocks.authenticateAgentToken.mockResolvedValue({
      tokenId: "tok-2",
      userId: "user-1",
      scopes: [
        "notifications:read",
        "notifications:write",
        "profile:read",
        "projects:read",
      ],
    });
    mocks.notificationFindMany.mockResolvedValue([
      {
        id: "n-1",
        type: "MENTION",
        title: "Ping",
        message: "Check proposal",
        isRead: false,
        actionUrl: "/feed/1",
        createdAt: new Date("2026-12-11T14:00:00Z"),
      },
    ]);
    mocks.notificationCount.mockResolvedValue(1);
    mocks.notificationUpdateMany.mockResolvedValue({ count: 1 });
    mocks.notificationFindFirst.mockResolvedValue({ id: "n-1", isRead: true });
    mocks.userFindUnique.mockResolvedValue({
      id: "user-1",
      name: "Jade",
      bio: "Researcher",
      location: "Austin",
      userType: "MEMBER",
      isVerified: true,
      level: 3,
      tier: "VERIFIED",
      totalXP: 120,
      verificationLevel: "STANDARD",
      createdAt: new Date("2026-01-01T00:00:00Z"),
    });
    mocks.projectFindMany.mockResolvedValue([
      {
        id: "proj-1",
        slug: "reef-sensor",
        title: "Reef Sensor",
        summary: "Open ocean telemetry",
        status: "ACTIVE",
        projectType: "OPEN_SOURCE",
        fundingGoal: { toString: () => "5000" },
        fundingGoalUnit: "USD",
        currentFunding: { toString: () => "1250" },
        createdById: "user-1",
        updatedAt: new Date("2026-05-01T00:00:00Z"),
      },
    ]);

    const callTool = async (
      name: string,
      args: Record<string, unknown> = {},
    ) => {
      const res = await POST(
        new Request("https://ardanova.com/api/mcp", {
          method: "POST",
          headers: { Authorization: "Bearer ard_agent_test" },
          body: JSON.stringify({
            jsonrpc: "2.0",
            id: name,
            method: "tools/call",
            params: { name, arguments: args },
          }),
        }),
      );
      expect(res.status).toBe(200);
      return (await res.json()) as {
        result: { isError: boolean; content: Array<{ text: string }> };
      };
    };

    const notifRes = await callTool("list_my_notifications", {
      unreadOnly: true,
    });
    expect(notifRes.result.isError).toBe(false);
    expect(JSON.parse(notifRes.result.content[0]?.text ?? "{}")).toMatchObject({
      unreadCount: 1,
      count: 1,
    });

    const markRes = await callTool("mark_notification_read", {
      notificationId: "n-1",
    });
    expect(markRes.result.isError).toBe(false);
    expect(JSON.parse(markRes.result.content[0]?.text ?? "{}")).toMatchObject({
      ok: true,
      id: "n-1",
      alreadyRead: false,
    });

    const profileRes = await callTool("get_my_profile");
    expect(profileRes.result.isError).toBe(false);
    expect(
      JSON.parse(profileRes.result.content[0]?.text ?? "{}"),
    ).toMatchObject({
      id: "user-1",
      tier: "VERIFIED",
      untrusted_server_text: { name: "Jade" },
    });

    const projRes = await callTool("list_my_projects", { limit: 10 });
    expect(projRes.result.isError).toBe(false);
    expect(JSON.parse(projRes.result.content[0]?.text ?? "{}")).toMatchObject({
      count: 1,
      projects: [{ id: "proj-1", isOwner: true }],
    });
  });
});
