import type { ReactNode } from "react";

import { cn } from "~/lib/utils";

/** Names what is absent and offers exactly one next step. See `src/components/ui/AGENTS.md` §page-kit. */
export function EmptyState({
  title,
  description,
  action,
  variant = "standard",
  className,
}: {
  title: string;
  description?: string;
  /** One `Button`; a second action is a layout problem, not a prop. */
  action?: ReactNode;
  variant?: "standard" | "compact";
  className?: string;
}) {
  return (
    <div
      data-variant={variant}
      className={cn(
        "border-border flex flex-col items-start gap-3 border-2 border-dashed",
        variant === "compact" ? "p-4" : "min-h-56 justify-center p-6",
        className,
      )}
    >
      <h2 className="text-lg font-bold">{title}</h2>
      {description ? (
        <p className="text-muted-foreground max-w-prose text-sm leading-6">
          {description}
        </p>
      ) : null}
      {action}
    </div>
  );
}
