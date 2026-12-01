import { clsx, type ClassValue } from "clsx";
import { twMerge } from "tailwind-merge";

export function cn(...inputs: ClassValue[]) {
  return twMerge(clsx(inputs));
}

// eslint-disable-next-line no-control-regex
const CONTROL_OR_EDGE_SPACE = /[\u0000-\u0020\u007f-\u009f]/;

/**
 * The normalised href for a member-supplied link, or null. Only absolute http(s) URLs without
 * credentials pass; every other scheme, relative or scheme-relative value, and any value with
 * control characters or edge whitespace is refused (render it as text, not a link).
 */
export function safeExternalUrl(value: unknown): string | null {
  if (typeof value !== "string" || value.length === 0 || value.length > 2048) {
    return null;
  }
  if (value !== value.trim()) {
    return null;
  }
  if (/[\u0000-\u001f\u007f-\u009f]/.test(value)) return null;
  try {
    const url = new URL(value);
    if (url.protocol !== "http:" && url.protocol !== "https:") return null;
    if (url.username || url.password) return null;
    return url.href;
  } catch {
    return null;
  }
}

type DateOnlyInput = string | Date | null | undefined;

const MILLISECONDS_PER_DAY = 86_400_000;
const DATE_ONLY_PATTERN = /^(\d{4})-(\d{2})-(\d{2})$/;

/** The stored instant's UTC calendar date as YYYY-MM-DD, or null when unparseable. */
export function dateOnlyKey(value: DateOnlyInput): string | null {
  if (value === null || value === undefined || value === "") return null;
  const instant = value instanceof Date ? value : new Date(value);
  if (Number.isNaN(instant.getTime())) return null;
  return instant.toISOString().slice(0, 10);
}

/** The viewer's local calendar date (today) as YYYY-MM-DD. */
export function localDateKey(now: Date = new Date()): string {
  const month = String(now.getMonth() + 1).padStart(2, "0");
  const day = String(now.getDate()).padStart(2, "0");
  return `${String(now.getFullYear()).padStart(4, "0")}-${month}-${day}`;
}

/**
 * Formats a date-only value (stored as midnight UTC) by its UTC calendar date, so it reads the
 * same in every viewer timezone. Returns "" when the value is missing or unparseable.
 */
export function formatDateOnly(
  value: DateOnlyInput,
  options?: Intl.DateTimeFormatOptions,
  locale?: string,
): string {
  const key = dateOnlyKey(value);
  if (key === null) return "";
  const instant = new Date(`${key}T00:00:00.000Z`);
  return instant.toLocaleDateString(locale, { ...options, timeZone: "UTC" });
}

/** The value to send for a picked yyyy-mm-dd date: midnight UTC of that calendar date. */
export function dateOnlyToInstant(pickedDate: string): string {
  const match = DATE_ONLY_PATTERN.exec(pickedDate);
  const instant = match ? new Date(`${pickedDate}T00:00:00.000Z`) : null;
  if (
    !match ||
    !instant ||
    Number.isNaN(instant.getTime()) ||
    instant.toISOString().slice(0, 10) !== pickedDate
  ) {
    throw new RangeError(`Not a yyyy-mm-dd date: ${pickedDate}`);
  }
  return instant.toISOString();
}

/** Whole calendar days from the viewer's today to the date-only value (negative = past), or null. */
export function daysUntilDateOnly(
  value: DateOnlyInput,
  now: Date = new Date(),
): number | null {
  const key = dateOnlyKey(value);
  if (key === null) return null;
  const today = Date.parse(`${localDateKey(now)}T00:00:00.000Z`);
  return Math.round(
    (Date.parse(`${key}T00:00:00.000Z`) - today) / MILLISECONDS_PER_DAY,
  );
}

/** True once the viewer's calendar date is after the date-only value (due today is not past). */
export function isDateOnlyPast(
  value: DateOnlyInput,
  now: Date = new Date(),
): boolean {
  const days = daysUntilDateOnly(value, now);
  return days !== null && days < 0;
}
