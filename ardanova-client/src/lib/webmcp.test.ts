import { describe, expect, it, vi } from "vitest";
import {
  ARDANOVA_WEBMCP_TOOL_NAMES,
  registerArdaNovaWebMcpTools,
  type WebMcpToolDescriptor,
} from "./webmcp";

describe("ArdaNova Browser WebMCP", () => {
  it("registers all 4 read-only tools, clamps limits, and cleans up on sign-out", async () => {
    const registered = new Map<
      string,
      { execute: (args?: Record<string, unknown>) => Promise<unknown> }
    >();
    const modelContext = {
      registerTool: vi.fn((tool: WebMcpToolDescriptor) => {
        registered.set(tool.name, tool);
      }),
      unregisterTool: vi.fn((name: string) => {
        registered.delete(name);
      }),
    };

    const crawlFeed = vi.fn(async () => ({ items: [], nextCursor: null }));
    const listNotifications = vi.fn(async () => ({ items: [] }));
    const getProfile = vi.fn(async () => ({ id: "u1" }));
    const listProjects = vi.fn(async () => []);

    const cleanup = registerArdaNovaWebMcpTools(
      { crawlFeed, listNotifications, getProfile, listProjects },
      modelContext,
    );

    expect(Array.from(registered.keys())).toEqual([
      ...ARDANOVA_WEBMCP_TOOL_NAMES,
    ]);

    await registered.get("ardanova_crawl_feed")!.execute({ limit: 999 });
    expect(crawlFeed).toHaveBeenCalledWith({ limit: 50, cursor: undefined });

    await registered.get("ardanova_list_notifications")!.execute({ limit: -5 });
    expect(listNotifications).toHaveBeenCalledWith({ page: 1, pageSize: 1 });

    await registered.get("ardanova_get_profile")!.execute();
    expect(getProfile).toHaveBeenCalledTimes(1);

    await registered.get("ardanova_list_projects")!.execute({ limit: 15 });
    expect(listProjects).toHaveBeenCalledWith({ limit: 15, page: 1 });

    // Non-object / null args from malformed callers must safely fall back to clamped defaults
    await (
      registered.get("ardanova_crawl_feed")!.execute as (
        arg: unknown,
      ) => Promise<unknown>
    )(null);
    expect(crawlFeed).toHaveBeenLastCalledWith({
      limit: 20,
      cursor: undefined,
    });

    cleanup();
    expect(registered.size).toBe(0);
  });

  it("no-ops cleanly when browser modelContext is unavailable", () => {
    const cleanup = registerArdaNovaWebMcpTools(
      {
        crawlFeed: vi.fn(),
        listNotifications: vi.fn(),
        getProfile: vi.fn(),
        listProjects: vi.fn(),
      },
      null,
    );
    expect(() => cleanup()).not.toThrow();
  });
});
