import { publicCanonical } from "~/lib/site";

import {
  noteCanonical,
  notes,
  patternCanonical,
  patterns,
  patternsReviewedAt,
} from "./writing";

const newestNoteDate = notes
  .map((note) => note.publishedAt)
  .sort()
  .at(-1)!;

export type IndexableUrl = {
  url: string;
  lastModified: string;
};

/**
 * Public indexable URLs. News is an empty shelf (noindex) and session-gated
 * app routes stay out.
 */
export function indexableUrls(): IndexableUrl[] {
  return [
    { url: publicCanonical("/"), lastModified: "2026-11-10" },
    { url: publicCanonical("/terms"), lastModified: "2026-11-10" },
    { url: publicCanonical("/privacy"), lastModified: "2026-11-10" },
    { url: publicCanonical("/contact"), lastModified: "2026-11-15" },
    { url: publicCanonical("/notes"), lastModified: newestNoteDate },
    ...notes.map((note) => ({
      url: noteCanonical(note.slug),
      lastModified: note.publishedAt,
    })),
    { url: publicCanonical("/patterns"), lastModified: patternsReviewedAt },
    ...patterns.map((pattern) => ({
      url: patternCanonical(pattern.slug),
      lastModified: patternsReviewedAt,
    })),
  ];
}
