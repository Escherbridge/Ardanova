"use client";

import { createContext, useContext, type ReactNode } from "react";
import Link from "next/link";
import { CalendarDays, MapPin } from "lucide-react";

import { cn } from "~/lib/utils";

/** The shared rhythm: optional 16px/600 title, 15px text, two clamped lines on object cards. */

/** Where an object card's title goes: the card's own page, the same target as its primary action. */
export const BodyTitleHref = createContext<string | null>(null);

export function BodyTitle({
  children,
  className,
}: {
  children: ReactNode;
  className?: string;
}) {
  const href = useContext(BodyTitleHref);
  return (
    <h3
      className={cn(
        "mt-3 text-base leading-snug font-semibold break-words group-data-[density=compact]/card:mt-1 group-data-[density=compact]/card:text-sm",
        className,
      )}
    >
      {href ? (
        <Link
          href={href}
          className="hover:text-primary focus-visible:outline-ring transition-colors focus-visible:outline-2"
        >
          {children}
        </Link>
      ) : (
        children
      )}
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

/** When an event runs and where: "Sat, 10 Jan, 6:00 PM - 8:00 PM" and the place when the card has one. */
export function EventWhen({
  startsAt,
  endsAt,
  location,
}: {
  startsAt: string;
  endsAt?: string | null;
  location?: string | null;
}) {
  const when = new Date(startsAt);
  if (Number.isNaN(when.getTime())) return null;
  const end = endsAt ? new Date(endsAt) : null;
  const place = location?.trim();
  return (
    <p className="mt-2 flex flex-wrap items-center gap-x-4 gap-y-1 font-mono text-xs">
      <span className="inline-flex items-center gap-1.5">
        <CalendarDays aria-hidden className="size-3.5" />
        <time dateTime={startsAt} suppressHydrationWarning>
          {when.toLocaleString(undefined, {
            weekday: "short",
            day: "numeric",
            month: "short",
            hour: "numeric",
            minute: "2-digit",
            ...(end ? {} : { timeZoneName: "short" }),
          })}
        </time>
        {end && !Number.isNaN(end.getTime()) ? (
          <>
            {" - "}
            <time dateTime={endsAt ?? undefined} suppressHydrationWarning>
              {end.toLocaleTimeString(undefined, {
                hour: "numeric",
                minute: "2-digit",
                timeZoneName: "short",
              })}
            </time>
          </>
        ) : null}
      </span>
      {place ? (
        <span className="inline-flex min-w-0 items-center gap-1.5 break-all">
          <MapPin aria-hidden className="size-3.5 shrink-0" />
          {place}
        </span>
      ) : null}
    </p>
  );
}

/** A short "Mon, 3 Dec" date for facts such as when a vote closes. */
export function shortDate(isoTimestamp: string): string | null {
  const date = new Date(isoTimestamp);
  if (Number.isNaN(date.getTime())) return null;
  return date.toLocaleDateString(undefined, {
    weekday: "short",
    day: "numeric",
    month: "short",
  });
}
