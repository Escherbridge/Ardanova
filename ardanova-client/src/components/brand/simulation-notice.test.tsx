import { renderToStaticMarkup } from "react-dom/server";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { ResolvedSimulationNotice } from "./simulation-notice";

/** Fakes only the network edge: what the backend's anonymous /health answers. */
function backendHealth(answer: () => Response | Promise<Response>) {
  vi.stubGlobal(
    "fetch",
    vi.fn(async () => answer()),
  );
}

async function renderNotice(): Promise<string> {
  return renderToStaticMarkup(
    await ResolvedSimulationNotice({
      includeAzoa: true,
      includeLegalAdvice: true,
    }),
  );
}

describe("sandbox notice on /news, /notes and /patterns", () => {
  beforeEach(() => {
    vi.stubEnv("API_URL", "http://backend.test");
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.unstubAllEnvs();
  });

  it("says practice mode when the backend reports a simulated economy", async () => {
    backendHealth(() => Response.json({ economy: "simulated" }));
    const html = await renderNotice();
    expect(html).toContain('<p role="status"');
    expect(html).toContain("Practice mode: nothing here has real value.");
    expect(html).toContain("simulated workflow payloads");
    expect(html).toContain("do not automatically create legal ownership");
  });

  it("says test network, not practice mode, when the backend reports testnet", async () => {
    backendHealth(() =>
      Response.json({ economy: "testnet", network: "algorand-testnet" }),
    );
    const html = await renderNotice();
    expect(html).toContain('role="status"');
    expect(html).toContain("Practice mode on the test network: funds here have no real value.");
    expect(html).not.toMatch(/practice mode|simulated/i);
    expect(html).toContain("do not automatically create legal ownership");
  });

  it("shows no economy status when the economy is live", async () => {
    backendHealth(() => Response.json({ economy: "live" }));
    const html = await renderNotice();
    expect(html).not.toMatch(
      /role="status"|practice mode|test network|simulated|sandbox|demo/i,
    );
    expect(html).toContain("do not automatically create legal ownership");
    expect(html).toContain("not legal advice");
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
    [
      "testnet with a mismatch",
      () => Response.json({ economy: "testnet", mismatch: true }),
    ],
  ])("never drops the banner on %s", async (_name, answer) => {
    backendHealth(answer);
    const html = await renderNotice();
    expect(html).toContain("Practice mode: nothing here has real value.");
    expect(html).toContain("do not automatically create legal ownership");
  });
});
