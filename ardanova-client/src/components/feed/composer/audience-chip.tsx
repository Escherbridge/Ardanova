"use client";

import { useEffect, useId, useRef, useState } from "react";
import { Check, ChevronDown } from "lucide-react";

import { cn } from "~/lib/utils";

import {
  audienceDescription,
  audienceLabel,
  type FieldNoteAudience,
} from "../field-note-audience";

/**
 * Who can read a note, as one chip: a button showing the current value that opens a listbox whose options carry the
 * explanation. Escape and a click outside close it; focus returns to the chip.
 */
export function AudienceChip({
  value,
  options,
  onChange,
  projectIsDraft = false,
}: {
  value: FieldNoteAudience;
  options: readonly FieldNoteAudience[];
  onChange: (audience: FieldNoteAudience) => void;
  projectIsDraft?: boolean;
}) {
  const listId = useId();
  const root = useRef<HTMLDivElement>(null);
  const chip = useRef<HTMLButtonElement>(null);
  const [open, setOpen] = useState(false);

  useEffect(() => {
    if (!open) return;
    const away = (event: PointerEvent) => {
      if (!root.current?.contains(event.target as Node)) setOpen(false);
    };
    document.addEventListener("pointerdown", away);
    return () => document.removeEventListener("pointerdown", away);
  }, [open]);

  const close = () => {
    setOpen(false);
    chip.current?.focus();
  };

  return (
    <div
      ref={root}
      className="relative"
      onKeyDown={(event) => {
        if (event.key === "Escape" && open) {
          event.stopPropagation();
          close();
        }
      }}
    >
      <button
        ref={chip}
        type="button"
        aria-haspopup="listbox"
        aria-expanded={open}
        aria-controls={open ? listId : undefined}
        aria-label={`Who can read: ${audienceLabel(value)}`}
        onClick={() => setOpen((current) => !current)}
        className="border-border hover:border-foreground focus-visible:outline-ring inline-flex min-h-11 items-center gap-2 border px-2.5 text-sm transition-colors focus-visible:outline-2 focus-visible:outline-offset-1"
      >
        <span className="text-muted-foreground font-mono text-xs font-semibold tracking-[0.08em] uppercase">
          Who can read
        </span>
        <span className="font-medium">{audienceLabel(value)}</span>
        <ChevronDown aria-hidden className="text-muted-foreground size-4" />
      </button>

      {open ? (
        <ul
          id={listId}
          role="listbox"
          aria-label="Who can read"
          className="border-foreground bg-card absolute bottom-full left-0 z-20 mb-1 w-72 max-w-[calc(100vw-2rem)] border shadow-[4px_4px_0_0_var(--foreground)]"
        >
          {options.map((option) => (
            <li
              key={option}
              role="option"
              aria-selected={option === value}
              tabIndex={0}
              onClick={() => {
                onChange(option);
                close();
              }}
              onKeyDown={(event) => {
                if (event.key === "Enter" || event.key === " ") {
                  event.preventDefault();
                  onChange(option);
                  close();
                }
              }}
              className={cn(
                "hover:bg-secondary focus-visible:outline-ring flex min-h-11 cursor-pointer items-start gap-2 px-3 py-2 focus-visible:outline-2 focus-visible:-outline-offset-2",
              )}
            >
              <Check
                aria-hidden
                className={cn(
                  "mt-0.5 size-4 shrink-0",
                  option === value ? "" : "invisible",
                )}
              />
              <span className="min-w-0">
                <span className="block text-sm font-semibold">
                  {audienceLabel(option)}
                </span>
                <span className="text-muted-foreground block text-xs">
                  {audienceDescription(option, { projectIsDraft })}
                </span>
              </span>
            </li>
          ))}
        </ul>
      ) : null}
    </div>
  );
}
