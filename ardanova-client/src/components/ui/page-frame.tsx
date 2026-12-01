import type { ReactNode } from "react";

import { cn } from "~/lib/utils";

export type PageFrameVariant = "reading" | "standard" | "wide" | "canvas";

const FRAME_WIDTH: Record<PageFrameVariant, string> = {
  reading: "max-w-[52rem]",
  standard: "max-w-[80rem]",
  wide: "max-w-[96rem]",
  canvas: "max-w-none",
};

/** Width-bounded page column; the shell owns `<main>` and gutters. See `src/components/ui/AGENTS.md` §page-kit. */
export function PageFrame({
  variant = "standard",
  className,
  children,
}: {
  variant?: PageFrameVariant;
  className?: string;
  children: ReactNode;
}) {
  return (
    <div
      data-frame={variant}
      className={cn(
        "mx-auto w-full space-y-6",
        FRAME_WIDTH[variant],
        className,
      )}
    >
      {children}
    </div>
  );
}
