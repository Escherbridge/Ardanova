import type { ReactNode } from "react";
import { X } from "lucide-react";

import { cn } from "~/lib/utils";

/** Row of labelled filter controls with a hairline close. See `src/components/ui/AGENTS.md` §page-kit. */
export function FilterBar({
  children,
  trailing,
  className,
}: {
  children: ReactNode;
  /** Right-aligned slot, e.g. a result count or sort. */
  trailing?: ReactNode;
  className?: string;
}) {
  return (
    <div
      role="group"
      aria-label="Filters"
      className={cn(
        "border-border flex flex-wrap items-center gap-2 border-b pb-3",
        className,
      )}
    >
      {children}
      {trailing ? <div className="ml-auto">{trailing}</div> : null}
    </div>
  );
}

/** One active filter; the button clears it. */
export function FilterChip({
  label,
  onClear,
}: {
  label: string;
  onClear: () => void;
}) {
  return (
    <span className="border-border bg-secondary inline-flex items-center gap-1 border font-mono text-xs tracking-[0.08em] uppercase">
      <span className="py-1 pl-2">{label}</span>
      <button
        type="button"
        onClick={onClear}
        aria-label={`Clear ${label} filter`}
        className="focus-visible:ring-ring hover:bg-border inline-flex min-h-11 min-w-11 items-center justify-center focus-visible:ring-2 focus-visible:outline-none"
      >
        <X className="size-3.5" aria-hidden="true" />
      </button>
    </span>
  );
}
