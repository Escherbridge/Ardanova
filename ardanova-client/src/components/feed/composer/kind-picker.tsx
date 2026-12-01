"use client";

import { useRef, type KeyboardEvent } from "react";

import { cn } from "~/lib/utils";

import type { ComposerKind } from "./composer-kinds";

/** Id of a kind's radio, so the writing surface can be described by the chosen kind. */
export const kindRadioId = (baseId: string, kind: ComposerKind) =>
  `${baseId}-kind-${kind}`;

/**
 * "What are you posting" as a radio group drawn as tabs on the sheet's top edge: roving tabindex, arrow keys move and
 * choose, Home/End jump. Asking for help takes the help card's red rule.
 */
export function KindPicker({
  baseId,
  value,
  onChange,
  options,
}: {
  baseId: string;
  value: ComposerKind;
  onChange: (kind: ComposerKind) => void;
  options: readonly { id: ComposerKind; label: string }[];
}) {
  const radios = useRef(new Map<ComposerKind, HTMLButtonElement>());

  const move = (event: KeyboardEvent<HTMLDivElement>) => {
    const step =
      event.key === "ArrowRight" || event.key === "ArrowDown"
        ? 1
        : event.key === "ArrowLeft" || event.key === "ArrowUp"
          ? -1
          : 0;
    const edge =
      event.key === "Home" ? 0 : event.key === "End" ? options.length - 1 : -1;
    if (step === 0 && edge === -1) return;
    event.preventDefault();
    const current = options.findIndex((option) => option.id === value);
    const next =
      edge >= 0 ? edge : (current + step + options.length) % options.length;
    const target = options[next];
    if (!target) return;
    onChange(target.id);
    radios.current.get(target.id)?.focus();
  };

  return (
    <div
      role="radiogroup"
      aria-label="What are you posting"
      onKeyDown={move}
      className="border-border flex flex-wrap border-b"
    >
      {options.map((option) => {
        const checked = option.id === value;
        return (
          <button
            key={option.id}
            ref={(node) => {
              if (node) radios.current.set(option.id, node);
              else radios.current.delete(option.id);
            }}
            id={kindRadioId(baseId, option.id)}
            type="button"
            role="radio"
            aria-checked={checked}
            tabIndex={checked ? 0 : -1}
            onClick={() => onChange(option.id)}
            className={cn(
              "border-border focus-visible:outline-ring relative min-h-11 flex-1 border-r px-3 text-left text-[13px] leading-tight font-semibold transition-colors last:border-r-0 focus-visible:outline-2 focus-visible:-outline-offset-2 sm:flex-none sm:px-4",
              "after:absolute after:inset-x-0 after:-bottom-px after:h-[2px] after:origin-left after:transition-transform motion-reduce:after:transition-none",
              checked
                ? "bg-card text-foreground after:scale-x-100"
                : "bg-muted/40 text-muted-foreground hover:text-foreground after:scale-x-0",
              option.id === "ask" ? "after:bg-primary" : "after:bg-foreground",
            )}
          >
            {option.label}
          </button>
        );
      })}
    </div>
  );
}
