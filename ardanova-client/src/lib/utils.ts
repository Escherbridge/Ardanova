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
