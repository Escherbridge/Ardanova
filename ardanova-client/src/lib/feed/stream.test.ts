import { describe, expect, it } from "vitest";

import { mergeFeedPages, withCardPatched } from "./stream";

type Card = { id: string; copy: string };
const served = (id: string): Card => ({ id, copy: "stream" });

describe("mergeFeedPages", () => {
  it("shows a card repeated across pages once, in its first place and first copy", () => {
    const pages = [
      { items: [served("a")] },
      { items: [{ id: "a", copy: "repeat" }, served("c")] },
    ];
    expect(mergeFeedPages<Card>(pages)).toEqual([served("a"), served("c")]);
  });

  it("is empty before the first page lands", () => {
    expect(mergeFeedPages<Card>(undefined)).toEqual([]);
  });
});

describe("withCardPatched: an ask edit reaches every cached copy", () => {
  it("patches only the matching card, on every page, and keeps the rest of the cache", () => {
    const cache = {
      pageParams: [null, "c1"],
      pages: [
        { items: [served("a"), served("ask")], nextCursor: "c1" },
        { items: [served("ask")], nextCursor: null },
      ],
    };

    const patch = (data: typeof cache | undefined) =>
      withCardPatched<Card, typeof cache>(data, "ask", { copy: "edited" });

    expect(patch(cache)).toEqual({
      pageParams: [null, "c1"],
      pages: [
        {
          items: [served("a"), { id: "ask", copy: "edited" }],
          nextCursor: "c1",
        },
        { items: [{ id: "ask", copy: "edited" }], nextCursor: null },
      ],
    });
    // No cache for a scope yet: nothing to patch, nothing created.
    expect(patch(undefined)).toBeUndefined();
  });
});
