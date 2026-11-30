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

  it("claims a simulated economy only when the backend reports one", async () => {
    backendHealth(() => Response.json({ economy: "simulated" }));
    const html = await renderNotice();
    expect(html).toContain("ECONOMY: SIMULATED");
    expect(html).toContain("simulated workflow payloads");
    expect(html).toContain("do not automatically create legal ownership");
  });

  it("drops every simulated claim when the economy is live", async () => {
    backendHealth(() => Response.json({ economy: "live" }));
    const html = await renderNotice();
    expect(html).not.toMatch(/simulated|sandbox|demo/i);
    expect(html).toContain("do not automatically create legal ownership");
    expect(html).toContain("not legal advice");
  });

  it.each([
    ["server error", () => new Response("down", { status: 503 })],
    ["network failure", () => Promise.reject(new TypeError("fetch failed"))],
    ["disabled economy", () => Response.json({ economy: "disabled" })],
  ])("makes no simulated claim on %s", async (_name, answer) => {
    backendHealth(answer);
    const html = await renderNotice();
    expect(html).not.toMatch(/simulated|sandbox|demo/i);
    expect(html).toContain("do not automatically create legal ownership");
  });
});
