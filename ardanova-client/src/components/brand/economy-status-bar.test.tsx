import type { ReactNode } from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("~/components/layouts/authenticated-layout", () => ({
  default: ({ children }: { children: ReactNode }) => <>{children}</>,
}));

import PortfolioLayout from "~/app/portfolio/layout";
import PayoutsLayout from "~/app/settings/payouts/layout";
import VerificationLayout from "~/app/settings/verification/layout";
import { ResolvedEconomyStatus } from "./economy-status-bar";

const PRACTICE = "Practice mode: nothing here has real value.";
const occurrences = (html: string) => html.split(PRACTICE).length - 1;

describe("practice-mode line on pages that handle funds", () => {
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
    expect(html.indexOf(PRACTICE)).toBeLessThan(html.indexOf("page body"));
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

  it.each([
    ["simulated", PRACTICE],
    ["testnet", "Practice mode on the test network: funds here have no real value."],
    ["live", null],
  ])("%s economy reads %s", async (economy, line) => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => Response.json({ economy })),
    );
    const html = renderToStaticMarkup(await ResolvedEconomyStatus());
    if (line) expect(html).toContain(line);
    else expect(html).toBe("");
  });
});
