// @vitest-environment jsdom
import { render } from "@testing-library/react";
import { describe, expect, it } from "vitest";

import { isPatternSlug, noteBySlug, notes } from "~/lib/writing";

import { NoteBody } from "./articles";
import { quorumFloorRows } from "./quorum-table";

const governanceNotes = [
  "why-a-quorum-needs-a-floor",
  "one-member-one-vote-in-how-ardanova-counts",
] as const;

// Money and reward words; "share" is checked separately because a share of ballots is fine.
const moneyTerms =
  /\b(securit(y|ies)|equity|stakes?|profits?|dividends?|yield|invest(ment|or|ing)?|payouts?|tokens?|returns?|rewards?|earn(s|ed|ing)?)\b/i;
const sharesNearMoney =
  /\b(shares?)\b[^.]{0,40}\b(money|tokens?|funds?|ARDA|sponsors?|rewards?|contributions?)\b|\b(money|tokens?|funds?|ARDA|sponsors?|rewards?|contributions?)\b[^.]{0,40}\b(shares?)\b/i;

function internalPaths(root: HTMLElement): string[] {
  return [...root.querySelectorAll("a")]
    .map((anchor) => anchor.getAttribute("href") ?? "")
    .filter((href) => href.startsWith("/"));
}

function resolves(path: string): boolean {
  if (["/notes", "/terms", "/patterns"].includes(path)) return true;
  if (path.startsWith("/notes/"))
    return noteBySlug(path.slice(7)) !== undefined;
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

  it("keeps the governance notes free of money, reward and share-near-money language", () => {
    for (const slug of governanceNotes) {
      const { container, unmount } = render(<NoteBody slug={slug} />);
      const text = container.textContent ?? "";
      expect(text, slug).not.toMatch(moneyTerms);
      expect(text, slug).not.toMatch(sharesNearMoney);
      // The only "share" allowed is a share of ballots cast.
      const withoutBallotShares = text.replace(
        /\bshare of (the )?ballots/gi,
        "",
      );
      expect(withoutBallotShares, slug).not.toMatch(/\bshares?\b/i);
      unmount();
    }
  });

  it("points the voting note at the Terms and states no payment terms itself", () => {
    const { container } = render(
      <NoteBody slug="one-member-one-vote-in-how-ardanova-counts" />,
    );
    expect(container.querySelector('a[href="/terms"]')).not.toBeNull();
    expect(container.textContent).not.toMatch(/Stripe|Algorand/);
  });

  it("publishes a small-group table that matches the quorum rule", () => {
    const ballotsNeeded = (members: number, percent: number) =>
      Math.min(Math.max(Math.ceil((members * percent) / 100), 2, 1), members);
    expect(quorumFloorRows.map((row) => row.members)).toEqual([1, 2, 3, 5, 20]);
    for (const row of quorumFloorRows) {
      expect(row.ballots, `${row.members} members`).toBe(
        ballotsNeeded(row.members, 50),
      );
    }
    const { container } = render(
      <NoteBody slug="why-a-quorum-needs-a-floor" />,
    );
    const rendered = [...container.querySelectorAll("tbody tr")].map((tr) =>
      [...tr.querySelectorAll("td")].map((td) => Number(td.textContent)),
    );
    expect(rendered).toEqual(
      quorumFloorRows.map((row) => [row.members, row.ballots]),
    );
  });
});
