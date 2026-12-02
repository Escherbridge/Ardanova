import { renderToStaticMarkup } from "react-dom/server";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("~/server/auth", () => ({ authForPage: async () => null }));
vi.mock("~/trpc/server", () => ({
  HydrateClient: ({ children }: { children: React.ReactNode }) => children,
}));
vi.mock("~/components/brand/signal-canvas", () => ({
  SignalCanvas: () => null,
}));
vi.mock("~/components/marketing/home-primary-nav", () => ({
  HomePrimaryNavMenu: () => null,
}));

import Home from "./page";

/** Fakes only the network edge: what the backend's anonymous /health answers. */
function backendHealth(answer: () => Response | Promise<Response>) {
  const fetchSpy = vi.fn(async (_url: URL) => answer());
  vi.stubGlobal("fetch", fetchSpy);
  return fetchSpy;
}

async function renderHome(): Promise<string> {
  return renderToStaticMarkup(await Home());
}

describe("home economy banner", () => {
  beforeEach(() => {
    vi.stubEnv("API_URL", "http://backend.test");
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.unstubAllEnvs();
  });

  it("shows practice mode when the backend reports a simulated economy", async () => {
    const health = backendHealth(() => Response.json({ economy: "simulated" }));
    const html = await renderHome();
    expect(html).toContain("Practice mode: nothing here has real value.");
    expect(html).toContain('role="status"');
    expect(html).toContain("not a payment");
    expect(String(health.mock.calls[0]?.[0])).toBe(
      "http://backend.test/health",
    );
  });

  it("shows the test network notice when the backend reports testnet", async () => {
    backendHealth(() =>
      Response.json({ economy: "testnet", network: "algorand-testnet" }),
    );
    const html = await renderHome();
    expect(html).toContain("Practice mode on the test network: funds here have no real value.");
    expect(html).not.toContain("Practice mode");
  });

  it("omits the economy status when the backend reports a live economy", async () => {
    backendHealth(() => Response.json({ economy: "live" }));
    const html = await renderHome();
    expect(html).not.toMatch(
      /Practice mode|Test network|not a payment|Sandbox/,
    );
    expect(html).toContain("Legal boundary");
  });

  it.each([
    ["server error", () => new Response("down", { status: 503 })],
    ["network failure", () => Promise.reject(new TypeError("fetch failed"))],
    ["malformed body", () => new Response("<html>")],
    ["disabled economy", () => Response.json({ economy: "disabled" })],
    [
      "live with a mismatch",
      () => Response.json({ economy: "live", mismatch: true }),
    ],
  ])("keeps the practice-mode banner on %s", async (_name, answer) => {
    backendHealth(answer);
    const html = await renderHome();
    expect(html).toContain("Practice mode: nothing here has real value.");
  });

  it("keeps the practice-mode banner when the backend never answers", async () => {
    vi.useFakeTimers();
    try {
      vi.stubGlobal(
        "fetch",
        (_url: URL, init: RequestInit) =>
          new Promise((_resolve, reject) => {
            init.signal?.addEventListener("abort", () =>
              reject(new DOMException("aborted", "AbortError")),
            );
          }),
      );
      const pending = renderHome();
      await vi.advanceTimersByTimeAsync(2_000);
      expect(await pending).toContain(
        "Practice mode: nothing here has real value.",
      );
    } finally {
      vi.useRealTimers();
    }
  });
});
