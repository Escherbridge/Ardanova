// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";

import { Badge, stateTones, type StateTone } from "./badge";

afterEach(cleanup);

describe("badge tone", () => {
  it.each(Object.keys(stateTones) as StateTone[])(
    "%s tone replaces the variant colours with its own",
    (tone) => {
      render(<Badge tone={tone}>State</Badge>);
      const className = screen.getByText("State").className;

      for (const token of stateTones[tone].split(" ")) {
        expect(className).toContain(token);
      }
      expect(className).not.toMatch(/(^| )bg-primary( |$)/);
    },
  );

  it("without a tone the variant still applies", () => {
    render(<Badge variant="destructive">Late</Badge>);

    expect(screen.getByText("Late").className).toContain("bg-destructive");
  });
});
