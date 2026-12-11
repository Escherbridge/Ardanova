"use client";

export interface WebMcpToolDescriptor {
  name: string;
  description: string;
  inputSchema: Record<string, unknown>;
  execute: (args?: Record<string, unknown>) => Promise<unknown>;
}

export interface BrowserModelContext {
  registerTool?: (tool: WebMcpToolDescriptor) => void;
  unregisterTool?: (name: string) => void;
}

export interface ArdaNovaWebMcpReader {
  crawlFeed: (args: {
    limit: number;
    cursor?: string | null;
  }) => Promise<unknown>;
  listNotifications: (args: {
    page: number;
    pageSize: number;
  }) => Promise<unknown>;
  getProfile: () => Promise<unknown>;
  listProjects: (args: { limit: number; page: number }) => Promise<unknown>;
}

export const ARDANOVA_WEBMCP_TOOL_NAMES = [
  "ardanova_crawl_feed",
  "ardanova_list_notifications",
  "ardanova_get_profile",
  "ardanova_list_projects",
] as const;

export function getBrowserModelContext(): BrowserModelContext | null {
  if (typeof navigator === "undefined") return null;
  const candidate = (
    navigator as Navigator & { modelContext?: BrowserModelContext }
  ).modelContext;
  return candidate && typeof candidate.registerTool === "function"
    ? candidate
    : null;
}

export function isWebMcpSupported(): boolean {
  return getBrowserModelContext() !== null;
}

function clampLimit(raw: unknown, fallback = 20): number {
  if (typeof raw !== "number" && typeof raw !== "string") return fallback;
  if (typeof raw === "string" && raw.trim() === "") return fallback;
  const num = Number(raw);
  if (!Number.isFinite(num)) return fallback;
  return Math.min(50, Math.max(1, Math.trunc(num)));
}

function safeRecord(args: unknown): Record<string, unknown> {
  return args && typeof args === "object" && !Array.isArray(args)
    ? (args as Record<string, unknown>)
    : {};
}

export function buildArdaNovaWebMcpTools(
  reader: ArdaNovaWebMcpReader,
): WebMcpToolDescriptor[] {
  return [
    {
      name: "ardanova_crawl_feed",
      description:
        "Crawl the ArdaNova public/community feed using the signed-in browser session (read-only).",
      inputSchema: {
        type: "object",
        properties: {
          limit: { type: "integer", minimum: 1, maximum: 50 },
          cursor: { type: "string" },
        },
      },
      execute: (args) => {
        const safeArgs = safeRecord(args);
        const limit = clampLimit(safeArgs.limit, 20);
        const cursor =
          typeof safeArgs.cursor === "string" &&
          safeArgs.cursor.trim().length > 0
            ? safeArgs.cursor.trim()
            : undefined;
        return reader.crawlFeed({ limit, cursor });
      },
    },
    {
      name: "ardanova_list_notifications",
      description:
        "List recent account notifications for the signed-in user (read-only).",
      inputSchema: {
        type: "object",
        properties: {
          limit: { type: "integer", minimum: 1, maximum: 50 },
        },
      },
      execute: (args) => {
        const safeArgs = safeRecord(args);
        return reader.listNotifications({
          page: 1,
          pageSize: clampLimit(safeArgs.limit, 20),
        });
      },
    },
    {
      name: "ardanova_get_profile",
      description:
        "Read the signed-in user's ArdaNova profile summary (read-only).",
      inputSchema: { type: "object", properties: {} },
      execute: () => reader.getProfile(),
    },
    {
      name: "ardanova_list_projects",
      description:
        "List projects created by or involving the signed-in member (read-only).",
      inputSchema: {
        type: "object",
        properties: {
          limit: { type: "integer", minimum: 1, maximum: 50 },
        },
      },
      execute: (args) => {
        const safeArgs = safeRecord(args);
        return reader.listProjects({
          limit: clampLimit(safeArgs.limit, 20),
          page: 1,
        });
      },
    },
  ];
}

export function registerArdaNovaWebMcpTools(
  reader: ArdaNovaWebMcpReader,
  modelContext: BrowserModelContext | null = getBrowserModelContext(),
): () => void {
  if (!modelContext || typeof modelContext.registerTool !== "function") {
    return () => undefined;
  }

  const tools = buildArdaNovaWebMcpTools(reader);
  const registered: string[] = [];
  for (const tool of tools) {
    try {
      modelContext.registerTool(tool);
      registered.push(tool.name);
    } catch {
      // Ignore strict/partial browser WebMCP registration failures.
    }
  }

  return () => {
    if (typeof modelContext.unregisterTool !== "function") return;
    for (const name of registered) {
      try {
        modelContext.unregisterTool(name);
      } catch {
        // Ignore teardown errors when the browser has already cleared context.
      }
    }
  };
}
