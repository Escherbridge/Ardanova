import * as React from "react";
import { Slot } from "@radix-ui/react-slot";
import { cva, type VariantProps } from "class-variance-authority";

import { cn } from "~/lib/utils";

/** One state-tone table: `signal` needs you, `system` is in progress, the rest read as named. */
const stateTones = {
  neutral: "border-border bg-secondary text-secondary-foreground",
  signal: "border-primary bg-primary/10 text-primary",
  system: "border-system bg-system/10 text-system",
  success: "border-success bg-success/10 text-success",
  warning: "border-warning bg-warning/10 text-warning",
  danger: "border-destructive bg-destructive/10 text-destructive",
} as const;

type StateTone = keyof typeof stateTones;

const badgeVariants = cva(
  "inline-flex w-fit shrink-0 items-center justify-center gap-1.5 whitespace-nowrap border px-2.5 py-0.5 font-mono text-xs font-semibold uppercase tracking-[0.08em] transition-colors [&>svg]:pointer-events-none [&>svg]:size-3",
  {
    variants: {
      variant: {
        default: "border-primary bg-primary text-primary-foreground",
        secondary: "border-border bg-secondary text-secondary-foreground",
        destructive:
          "border-destructive bg-destructive text-destructive-foreground",
        outline: "border-border bg-transparent text-foreground",
        success: "border-success bg-success text-success-foreground",
        warning: "border-warning bg-warning text-warning-foreground",
        info: "border-system bg-system text-system-foreground",
        neon: "border-system bg-system text-system-foreground",
        "neon-pink": "border-primary bg-primary text-primary-foreground",
        "neon-green": "border-success bg-success text-success-foreground",
        "neon-purple":
          "border-neon-purple bg-neon-purple text-system-foreground",
        "neon-solid": "border-system bg-system text-system-foreground",
        "neon-pink-solid": "border-primary bg-primary text-primary-foreground",
        "neon-green-solid": "border-success bg-success text-success-foreground",
      },
      tone: stateTones,
      size: {
        default: "px-2.5 py-0.5 text-xs",
        sm: "px-2 py-0 text-xs",
        lg: "px-3 py-1 text-sm",
      },
    },
    defaultVariants: {
      variant: "default",
      size: "default",
    },
  },
);

export interface BadgeProps
  extends React.ComponentProps<"span">,
    VariantProps<typeof badgeVariants> {
  asChild?: boolean;
}

function Badge({
  className,
  variant,
  tone,
  size,
  asChild = false,
  ...props
}: BadgeProps) {
  const Comp = asChild ? Slot : "span";

  return (
    <Comp
      data-slot="badge"
      className={cn(
        badgeVariants({ variant: tone ? null : variant, tone, size }),
        className,
      )}
      {...props}
    />
  );
}

export { Badge, badgeVariants, stateTones, type StateTone };
