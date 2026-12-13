import * as pathToRegexp from "next/dist/compiled/path-to-regexp";
import { describe, expect, it } from "vitest";

import config from "../next.config.js";

/** Next's own compiled matcher, the one that serves `redirects()`; it ships without types. */
const { match, compile } = pathToRegexp as unknown as {
  match: (source: string) => (path: string) => false | { params: object };
  compile: (destination: string) => (params: object) => string;
};

type Rule = { source: string; destination: string; permanent: boolean };

/** Applies the first matching redirect rule the way Next does (path params substituted into destination). */
async function redirectFor(pathname: string) {
  const rules = await (
    config as unknown as { redirects: () => Promise<Rule[]> }
  ).redirects();
  for (const rule of rules) {
    const hit = match(rule.source)(pathname);
    if (hit) {
      return {
        rule,
        location: compile(rule.destination)(
          hit.params as Record<string, string[]>,
        ),
      };
    }
  }
  return null;
}

describe("/wallet redirects", () => {
  it.each([
    ["/wallet", "/portfolio"],
    ["/wallet/add-funds", "/portfolio/add-funds"],
    ["/wallet/withdraw", "/portfolio/withdraw"],
  ])("%s goes to %s as a temporary redirect", async (from, to) => {
    const result = await redirectFor(from);
    expect(result?.location).toBe(to);
    expect(result?.rule.permanent).toBe(false);
  });

  it("puts no query in the destination, so Next carries ?intent= through unchanged", async () => {
    const result = await redirectFor("/wallet/add-funds");
    expect(result?.rule.destination).not.toContain("?");
  });
});
