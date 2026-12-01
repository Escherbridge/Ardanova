import { describe, expect, it } from "vitest";

import { safeExternalUrl } from "./utils";

describe("safeExternalUrl", () => {
  it.each([
    ["http://example.com", "http://example.com/"],
    ["https://example.com/a?b=1#c", "https://example.com/a?b=1#c"],
    ["javascript:alert(1)", null],
    ["JAVASCRIPT:alert(1)", null],
    ["  javascript:alert(1)", null],
    ["java\nscript:alert(1)", null],
    ["https://example.com/\nx", null],
    [" https://example.com", null],
    ["data:text/html,<script>alert(1)</script>", null],
    ["vbscript:msgbox(1)", null],
    ["//evil.example", null],
    ["http://user:pass@example.com", null],
    ["/relative/path", null],
    ["", null],
    [undefined, null],
    [null, null],
    [42, null],
    [{}, null],
  ])("%j -> %j", (input, expected) => {
    expect(safeExternalUrl(input)).toBe(expected);
  });
});
