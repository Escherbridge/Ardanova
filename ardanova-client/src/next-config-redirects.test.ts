import { describe, expect, it } from "vitest";

import config from "../next.config.js";

describe("wallet redirects", () => {
  it("sends /wallet and /wallet/add-funds to the real wallet pages", async () => {
    const redirects = await (
      config as {
        redirects: () => Promise<{ source: string; destination: string }[]>;
      }
    ).redirects();
    const byDestination = Object.fromEntries(
      redirects.map((rule) => [rule.source, rule.destination]),
    );
    expect(byDestination["/wallet"]).toBe("/portfolio");
    expect(byDestination["/wallet/add-funds"]).toBe("/portfolio/add-funds");
  });
});
