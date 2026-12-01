"use client";

import { RefreshCw } from "lucide-react";

/** The count a pill shows: `capped` means the API stopped counting at 99. */
export const updatedLabel = (count: number, capped: boolean) =>
  capped || count > 99 ? "99+ updated" : `${count} updated`;

/**
 * "N updated": cards moved since the page was pinned. The live region is always mounted and has no height, so the
 * pill appearing never pushes the stream down; it floats over the stream's top edge, sticky while scrolling.
 */
export function UpdatedPill({
  count,
  capped,
  onClick,
  pending = false,
}: {
  count: number;
  capped: boolean;
  onClick: () => void;
  pending?: boolean;
}) {
  return (
    <div
      aria-live="polite"
      className="pointer-events-none sticky top-16 z-20 flex h-0 justify-center"
    >
      {count > 0 ? (
        <button
          type="button"
          onClick={onClick}
          disabled={pending}
          className="bg-foreground text-background focus-visible:outline-ring motion-safe:animate-in motion-safe:fade-in-0 pointer-events-auto mt-2 inline-flex min-h-11 items-center gap-2 px-4 text-sm font-semibold shadow-[4px_4px_0_0_var(--border)] focus-visible:outline-2 focus-visible:outline-offset-2 motion-safe:duration-200"
        >
          <RefreshCw
            aria-hidden
            className={pending ? "size-4 animate-spin" : "size-4"}
          />
          {updatedLabel(count, capped)}
        </button>
      ) : null}
    </div>
  );
}
