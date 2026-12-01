// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

import { Button } from "./button";

afterEach(cleanup);

describe("button", () => {
  it("a disabled button cannot be activated and is dimmed by colour, not opacity", () => {
    const onClick = vi.fn();
    render(
      <Button disabled onClick={onClick}>
        Save
      </Button>,
    );
    const button = screen.getByRole("button", { name: "Save" });

    fireEvent.click(button);

    expect((button as HTMLButtonElement).disabled).toBe(true);
    expect(onClick).not.toHaveBeenCalled();
    expect(button.className).toContain("disabled:text-muted-foreground");
    expect(button.className).toContain("disabled:bg-muted");
    expect(button.className).not.toMatch(/opacity/);
  });

  it.each([
    "default",
    "destructive",
    "outline",
    "secondary",
    "ghost",
    "link",
    "neon",
    "outline-neon",
  ] as const)("%s carries the 3px focus ring", (variant) => {
    render(<Button variant={variant}>Go</Button>);

    expect(screen.getByRole("button").className).toContain(
      "focus-visible:outline-3",
    );
  });

  it("only the default variant is the red primary; neon is outlined", () => {
    render(
      <>
        <Button>Primary</Button>
        <Button variant="neon">Neon</Button>
      </>,
    );

    expect(screen.getByRole("button", { name: "Primary" }).className).toContain(
      "bg-primary",
    );
    expect(screen.getByRole("button", { name: "Neon" }).className).not.toMatch(
      /(^| )bg-(system|primary)( |$)/,
    );
  });
});
