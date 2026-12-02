import { describe, expect, it } from "vitest";

import { createMediaRateLimiter } from "./media-rate-limit";

describe("media rate limiter", () => {
  it("does not forget an over-budget reader when the table fills", () => {
    const limiter = createMediaRateLimiter({
      readsPerWindow: 2,
      maxTracked: 2,
    });
    const now = 1_000;

    limiter.overBudget("attacker", now);
    limiter.overBudget("attacker", now);
    expect(limiter.overBudget("attacker", now)).toBe(true);

    // Flood with new readers: the attacker must stay throttled throughout.
    for (let reader = 0; reader < 20; reader += 1) {
      limiter.overBudget(`flood-${reader}`, now);
    }
    expect(limiter.overBudget("attacker", now)).toBe(true);
  });

  it("makes room by dropping expired windows first", () => {
    const limiter = createMediaRateLimiter({
      readsPerWindow: 1,
      maxTracked: 1,
    });

    limiter.overBudget("old", 0);
    limiter.overBudget("old", 0);
    expect(limiter.overBudget("new", 61_000)).toBe(false);
  });
});
