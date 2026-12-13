import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it, vi } from "vitest";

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

describe("home legal boundary", () => {
  it("keeps the legal boundary and carries no test, sandbox or practice label", async () => {
    const html = renderToStaticMarkup(await Home());
    expect(html).toContain("Legal boundary");
    expect(html).toContain("No openings?");
    expect(html).toContain("A sparring partner, not a ghostwriter.");
    expect(html).toContain("A record is not a promise of payment.");
    expect(html).toContain("do not automatically create legal ownership");
    expect(html).not.toMatch(
      /Practice mode|Test network|Sandbox|is simulated|not a payment and not a transfer/,
    );
  });
});
