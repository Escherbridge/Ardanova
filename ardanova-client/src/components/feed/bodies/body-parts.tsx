import type { ReactNode } from "react";
import { CalendarDays } from "lucide-react";

import { cn } from "~/lib/utils";

/** The shared rhythm: optional 16px/600 title, 15px text, two clamped lines on object cards. */

export function BodyTitle({
  children,
  className,
}: {
  children: ReactNode;
  className?: string;
}) {
  return (
    <h3
      className={cn(
        "mt-3 line-clamp-2 text-base leading-snug font-semibold break-words",
        className,
      )}
    >
      {children}
    </h3>
  );
}

export function BodyText({
  children,
  className,
}: {
  children: ReactNode;
  className?: string;
}) {
  return (
    <p
      className={cn(
        "mt-1.5 line-clamp-2 text-[15px] leading-relaxed break-words",
        className,
      )}
    >
      {children}
    </p>
  );
}

/** A quiet row of small facts under a title (assignee, paid, when). */
export function FactsRow({
  children,
  className,
}: {
  children: ReactNode;
  className?: string;
}) {
  return (
    <ul
      className={cn(
        "text-muted-foreground mt-2 flex flex-wrap items-center gap-x-4 gap-y-1 text-sm",
        className,
      )}
    >
      {children}
    </ul>
  );
}

export function Fact({
  icon,
  children,
}: {
  icon: ReactNode;
  children: ReactNode;
}) {
  return (
    <li className="inline-flex items-center gap-1.5">
      <span aria-hidden className="shrink-0 [&>svg]:size-3.5">
        {icon}
      </span>
      {children}
    </li>
  );
}

/** Aggregate progress only: the API never sends an amount or a backer, and neither does this. */
export function FundingMark({ percent }: { percent: number }) {
  const shown = Math.max(0, Math.min(100, Math.round(percent)));
  return (
    <div className="mt-3 flex items-center gap-3">
      <div
        role="progressbar"
        aria-label="Funded"
        aria-valuemin={0}
        aria-valuemax={100}
        aria-valuenow={shown}
        className="bg-secondary border-border h-1.5 flex-1 border"
      >
        <div className="bg-success h-full" style={{ width: `${shown}%` }} />
      </div>
      <span className="font-mono text-xs font-semibold">{shown}%</span>
    </div>
  );
}

export function EventWhen({ startsAt }: { startsAt: string }) {
  const when = new Date(startsAt);
  if (Number.isNaN(when.getTime())) return null;
  return (
    <p className="mt-2 flex items-center gap-1.5 font-mono text-xs">
      <CalendarDays aria-hidden className="size-3.5" />
      <time dateTime={startsAt} suppressHydrationWarning>
        {when.toLocaleString(undefined, {
          weekday: "short",
          day: "numeric",
          month: "short",
          hour: "numeric",
          minute: "2-digit",
        })}
      </time>
    </p>
  );
}
