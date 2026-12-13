import type { ReactNode } from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("~/components/layouts/authenticated-layout", () => ({
  default: ({ children }: { children: ReactNode }) => <>{children}</>,
}));

import PortfolioLayout from "~/app/portfolio/layout";
import PayoutsLayout from "~/app/settings/payouts/layout";
import VerificationLayout from "~/app/settings/verification/layout";
import {
  PAYMENTS_UNAVAILABLE,
  PaymentsNotice,
  ResolvedPaymentsNotice,
} from "./payments-notice";
import { ResolvedPaymentsGate } from "./payments-notice";

const occurrences = (html: string) =>
  html.split(PAYMENTS_UNAVAILABLE).length - 1;

describe("notice on pages that handle funds", () => {
  it.each([
    ["/portfolio and its add-funds and withdraw pages", PortfolioLayout],
    ["/settings/payouts", PayoutsLayout],
    ["/settings/verification", VerificationLayout],
  ])("%s show it once, before anything else loads", (_route, Layout) => {
    const html = renderToStaticMarkup(
      <Layout>
        <p>page body</p>
      </Layout>,
    );
    expect(occurrences(html)).toBe(1);
    expect(html.indexOf(PAYMENTS_UNAVAILABLE)).toBeLessThan(
      html.indexOf("page body"),
    );
  });
});

describe("what /health says", () => {
  beforeEach(() => {
    vi.stubEnv("API_URL", "http://backend.test");
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.unstubAllEnvs();
  });

  const failures: [string, () => Response | Promise<Response>][] = [
    ["server error", () => new Response("down", { status: 503 })],
    ["network failure", () => Promise.reject(new TypeError("fetch failed"))],
    ["malformed body", () => new Response("<html>")],
    ["disabled economy", () => Response.json({ economy: "disabled" })],
    ["simulated economy", () => Response.json({ economy: "simulated" })],
    ["testnet economy", () => Response.json({ economy: "testnet" })],
    [
      "live with a mismatch",
      () => Response.json({ economy: "live", mismatch: true }),
    ],
  ];

  it.each(failures)(
    "%s shows the notice and withholds the add-funds action",
    async (_name, answer) => {
      vi.stubGlobal(
        "fetch",
        vi.fn(async () => answer()),
      );
      const notice = renderToStaticMarkup(await ResolvedPaymentsNotice());
      expect(notice).toContain(PAYMENTS_UNAVAILABLE);
      const gated = renderToStaticMarkup(
        await ResolvedPaymentsGate({ children: <button>Add funds</button> }),
      );
      expect(gated).toContain(PAYMENTS_UNAVAILABLE);
      expect(gated).not.toContain("Add funds</button>");
      expect(notice + gated).not.toMatch(/practice|test network|sandbox/i);
    },
  );

  it("shows nothing and renders the add-funds action when the economy is live", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => Response.json({ economy: "live" })),
    );
    expect(renderToStaticMarkup(await ResolvedPaymentsNotice())).toBe("");
    const gated = renderToStaticMarkup(
      await ResolvedPaymentsGate({ children: <button>Add funds</button> }),
    );
    expect(gated).toContain("Add funds</button>");
    expect(gated).not.toContain(PAYMENTS_UNAVAILABLE);
    expect(renderToStaticMarkup(<PaymentsNotice mode="live" />)).toBe("");
  });
});
