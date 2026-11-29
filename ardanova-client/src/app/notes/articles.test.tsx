// @vitest-environment jsdom
import { render } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import { isPatternSlug, noteBySlug, notes } from "~/lib/writing";

import { NoteBody } from "./articles";

const moneyTerms =
  /\b(securit(y|ies)|equity|stakes?|profits?|dividends?|yield|invest(ment|or|ing)?|payouts?|tokens?|returns?)\b/i;

function internalPaths(root: HTMLElement): string[] {
  return [...root.querySelectorAll("a")]
    .map((anchor) => anchor.getAttribute("href") ?? "")
    .filter((href) => href.startsWith("/"));
}

function resolves(path: string): boolean {
  if (["/notes", "/terms", "/patterns"].includes(path)) return true;
  if (path.startsWith("/notes/")) return noteBySlug(path.slice(7)) !== undefined;
  if (path.startsWith("/patterns/")) return isPatternSlug(path.slice(10));
  return false;
}

describe("note pages", () => {
  it("only link to notes, patterns and pages that exist", () => {
    for (const note of notes) {
      const { container, unmount } = render(<NoteBody slug={note.slug} />);
      const broken = internalPaths(container).filter((path) => !resolves(path));
      expect(broken, note.slug).toEqual([]);
      for (const related of note.related) {
        expect(resolves(related.href), related.href).toBe(true);
      }
      unmount();
    }
  });

  it("keeps the two governance notes free of money language and says the economy is simulated", () => {
    for (const slug of [
      "why-a-quorum-needs-a-floor",
      "one-member-one-vote-in-the-code",
    ] as const) {
      const { container, unmount } = render(<NoteBody slug={slug} />);
      const text = container.textContent ?? "";
      expect(text, slug).not.toMatch(moneyTerms);
      expect(text, slug).toContain("Sources");
      unmount();
    }
    const { container } = render(
      <NoteBody slug="one-member-one-vote-in-the-code" />,
    );
    expect(container.textContent).toContain(
      "The economy on the deployed service is simulated.",
    );
  });
});
