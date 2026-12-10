import fs from "node:fs";
import path from "node:path";
import vm from "node:vm";

import { describe, expect, it } from "vitest";

import manifest from "./manifest";

const PUBLIC_DIR = path.resolve(__dirname, "../../public");
const SW_PATH = path.join(PUBLIC_DIR, "sw.js");

interface MockWindowClient {
  url: string;
  navigate?: (url: string) => Promise<{ focus?: () => Promise<void> } | null>;
}

interface SwHarness {
  handlers: Record<string, (event: Record<string, unknown>) => void>;
  shown: Array<{ title: string; options: Record<string, unknown> }>;
  opened: string[];
}

function loadSwHarness(clients: MockWindowClient[] = []): SwHarness {
  const swSource = fs.readFileSync(SW_PATH, "utf8");
  const handlers: Record<string, (event: Record<string, unknown>) => void> = {};
  const shown: Array<{ title: string; options: Record<string, unknown> }> = [];
  const opened: string[] = [];

  const selfMock = {
    location: { origin: "https://ardanova.example" },
    addEventListener: (name: string, handler: (event: Record<string, unknown>) => void) => {
      handlers[name] = handler;
    },
    skipWaiting: async () => undefined,
    registration: {
      showNotification: async (title: string, options: Record<string, unknown>) => {
        shown.push({ title, options });
      },
    },
    clients: {
      claim: async () => undefined,
      matchAll: async () => clients,
      openWindow: async (url: string) => {
        opened.push(url);
      },
    },
  };

  vm.runInNewContext(swSource, { self: selfMock, URL });
  return { handlers, shown, opened };
}

describe("PWA web app manifest", () => {
  it("exposes installable metadata and valid public icon assets", () => {
    const result = manifest();

    expect(result.name).toBe("ArdaNova");
    expect(result.short_name).toBe("ArdaNova");
    expect(result.start_url).toBe("/dashboard");
    expect(result.scope).toBe("/");
    expect(result.display).toBe("standalone");
    expect(result.background_color).toBe("#f4efeb");
    expect(result.theme_color).toBe("#151513");
    expect(result.icons?.length).toBeGreaterThanOrEqual(2);

    for (const icon of result.icons ?? []) {
      const iconPath = path.join(PUBLIC_DIR, icon.src.replace(/^\/+/, ""));
      expect(fs.existsSync(iconPath)).toBe(true);
    }

    expect(fs.existsSync(SW_PATH)).toBe(true);
  });

  it("uses a push-only service worker with open-redirect guards and generic notifications", async () => {
    const swSource = fs.readFileSync(SW_PATH, "utf8");
    expect(swSource).not.toMatch(/addEventListener\(\s*['"]fetch['"]/);

    const h = loadSwHarness();
    let pushDone: Promise<unknown> = Promise.resolve();
    h.handlers.push({
      data: {
        json: () => ({
          title: "PRIVATE_TITLE",
          body: "PRIVATE_BODY",
          url: "/settings/notifications?tab=push",
        }),
      },
      waitUntil: (promise: Promise<unknown>) => {
        pushDone = promise;
      },
    });
    await pushDone;
    expect(h.shown).toHaveLength(1);
    expect(h.shown[0].title).toBe("ArdaNova update");
    expect(h.shown[0].options.body).toBe("You have a new update in ArdaNova.");

    const blockedUrls: Array<string | null> = [
      "https://evil.example",
      "//evil.example",
      "/.//evil.example",
      "/..//evil.example",
      "/a/../..//evil.example",
      "/./\\evil.example",
      "/\t/evil.example",
      "/foo\nbar",
      "javascript:alert(1)",
      "data:text/html,hi",
      "",
      null,
    ];
    for (const badUrl of blockedUrls) {
      const clickHarness = loadSwHarness();
      let clickDone: Promise<unknown> = Promise.resolve();
      clickHarness.handlers.notificationclick({
        notification: { data: { url: badUrl }, close: () => undefined },
        waitUntil: (promise: Promise<unknown>) => {
          clickDone = promise;
        },
      });
      await clickDone;
      expect(clickHarness.opened).toEqual(["https://ardanova.example/dashboard"]);
    }

    const safeHarness = loadSwHarness();
    let safeDone: Promise<unknown> = Promise.resolve();
    safeHarness.handlers.notificationclick({
      notification: { data: { url: "/settings/notifications?tab=push" }, close: () => undefined },
      waitUntil: (promise: Promise<unknown>) => {
        safeDone = promise;
      },
    });
    await safeDone;
    expect(safeHarness.opened).toEqual(["https://ardanova.example/settings/notifications?tab=push"]);
  });

  it("falls back to openWindow when client.navigate() or async focus() rejects", async () => {
    const scenarios: MockWindowClient[] = [
      {
        url: "https://ardanova.example/dashboard",
        navigate: async () => {
          throw new Error("tab unloading");
        },
      },
      {
        url: "https://ardanova.example/dashboard",
        navigate: async () => ({
          focus: async () => {
            throw new Error("focus rejected");
          },
        }),
      },
    ];

    for (const client of scenarios) {
      const h = loadSwHarness([client]);
      let clickDone: Promise<unknown> = Promise.resolve();
      h.handlers.notificationclick({
        notification: { data: { url: "/settings/notifications" }, close: () => undefined },
        waitUntil: (promise: Promise<unknown>) => {
          clickDone = promise;
        },
      });
      await clickDone;
      expect(h.opened).toEqual(["https://ardanova.example/settings/notifications"]);
    }

    // Happy-path focus succeeds without calling openWindow, and 2-client fallback tries client #2 before openWindow
    let focusedCount = 0;
    const happyHarness = loadSwHarness([
      {
        url: "https://ardanova.example/dashboard",
        navigate: async () => ({
          focus: async () => {
            focusedCount += 1;
          },
        }),
      },
    ]);
    let happyDone: Promise<unknown> = Promise.resolve();
    happyHarness.handlers.notificationclick({
      notification: { data: { url: "/settings/notifications" }, close: () => undefined },
      waitUntil: (promise: Promise<unknown>) => {
        happyDone = promise;
      },
    });
    await happyDone;
    expect(focusedCount).toBe(1);
    expect(happyHarness.opened).toEqual([]);

    let secondFocused = false;
    const twoClientHarness = loadSwHarness([
      {
        url: "https://ardanova.example/dashboard",
        navigate: async () => ({
          focus: async () => {
            throw new Error("first tab focus failed");
          },
        }),
      },
      {
        url: "https://ardanova.example/chats",
        navigate: async () => ({
          focus: async () => {
            secondFocused = true;
          },
        }),
      },
    ]);
    let twoClientDone: Promise<unknown> = Promise.resolve();
    twoClientHarness.handlers.notificationclick({
      notification: { data: { url: "/settings/notifications" }, close: () => undefined },
      waitUntil: (promise: Promise<unknown>) => {
        twoClientDone = promise;
      },
    });
    await twoClientDone;
    expect(secondFocused).toBe(true);
    expect(twoClientHarness.opened).toEqual([]);
  });
});
