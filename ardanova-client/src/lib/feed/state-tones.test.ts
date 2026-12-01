import { describe, expect, it } from "vitest";

import { stateToneOf } from "./state-tones";

describe("stateToneOf: the one tone table", () => {
  it.each([
    [
      "system",
      ["OPEN", "OPENED", "SCHEDULED", "IN_REVIEW", "LIVE", "FUNDING_50"],
    ],
    ["signal", ["BLOCKED", "NEEDS_YOU", "HELP_REQUESTED"]],
    ["success", ["COMPLETED", "FUNDING_100", "PASSED", "FILLED"]],
    ["warning", ["CLOSING_SOON"]],
    ["danger", ["REJECTED", "FAILED", "CANCELLED"]],
    ["neutral", ["CLAIMED", "CLOSED", "ENDED", "SOMETHING_NEW"]],
  ] as const)("%s", (tone, codes) => {
    for (const code of codes) expect(stateToneOf(code)).toBe(tone);
  });

  it("reads a label the way it reads a code", () => {
    expect(stateToneOf("In review")).toBe("system");
    expect(stateToneOf("closing soon")).toBe("warning");
  });
});
