import type { ReactNode } from "react";

import { cn } from "~/lib/utils";

export type StateTone =
  | "neutral"
  | "signal"
  | "system"
  | "success"
  | "warning"
  | "danger";

/** Tone table: every entry maps to existing semantic tokens (text-safe variants for copy). */
const TONE_CLASSES: Record<StateTone, { badge: string; dot: string }> = {
  neutral: {
    badge: "border-border bg-secondary text-secondary-foreground",
    dot: "bg-muted-foreground",
  },
  signal: {
    badge: "border-primary bg-primary/10 text-primary",
    dot: "bg-primary",
  },
  system: {
    badge: "border-system bg-system/10 text-system",
    dot: "bg-system",
  },
  success: {
    badge: "border-success bg-success/10 text-success",
    dot: "bg-success",
  },
  warning: {
    badge: "border-warning bg-warning/10 text-warning",
    dot: "bg-warning",
  },
  danger: {
    badge: "border-destructive bg-destructive/10 text-destructive",
    dot: "bg-destructive",
  },
};

/** Square mono-caps state label; the tone carries meaning, the text carries the name. */
export function StateBadge({
  tone,
  children,
  dot = false,
  className,
}: {
  tone: StateTone;
  children: ReactNode;
  dot?: boolean;
  className?: string;
}) {
  const classes = TONE_CLASSES[tone];
  return (
    <span
      data-tone={tone}
      className={cn(
        "inline-flex w-fit shrink-0 items-center gap-1.5 border px-2 py-0.5 font-mono text-xs font-semibold tracking-[0.08em] whitespace-nowrap uppercase",
        classes.badge,
        className,
      )}
    >
      {dot ? (
        <span aria-hidden="true" className={cn("size-1.5", classes.dot)} />
      ) : null}
      {children}
    </span>
  );
}
