// @vitest-environment jsdom
import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "./select";

vi.stubGlobal(
  "ResizeObserver",
  class {
    observe = vi.fn();
    unobserve = vi.fn();
    disconnect = vi.fn();
  },
);
afterEach(cleanup);

describe("SelectItem", () => {
  it("does not crash the page when dynamic data yields an empty value", () => {
    render(
      <Select value="b" onValueChange={() => undefined}>
        <SelectTrigger aria-label="Pick">
          <SelectValue placeholder="Choose" />
        </SelectTrigger>
        <SelectContent>
          {["a", "", "b"].map((id, index) => (
            <SelectItem key={index} value={id}>{`Option ${id}`}</SelectItem>
          ))}
        </SelectContent>
      </Select>,
    );
    expect(screen.getByRole("combobox", { name: "Pick" }).textContent).toBe(
      "Option b",
    );
  });
});
