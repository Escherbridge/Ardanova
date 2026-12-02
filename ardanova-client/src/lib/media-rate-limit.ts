import { isIP } from "node:net";

const WINDOW_MS = 60_000;

type Entry = { windowStart: number; count: number };

/** Fixed-window counter per reader; the backend enforces the authoritative budget. */
export function createMediaRateLimiter({
  readsPerWindow,
  maxTracked,
}: {
  readsPerWindow: number;
  maxTracked: number;
}) {
  // Map insertion order doubles as recency: an entry is re-inserted on every hit.
  const entries = new Map<string, Entry>();

  function makeRoom(now: number): boolean {
    for (const [reader, entry] of entries) {
      if (now - entry.windowStart >= WINDOW_MS) entries.delete(reader);
    }
    if (entries.size < maxTracked) return true;
    // Evict the least recently used reader that is still within budget.
    for (const [reader, entry] of entries) {
      if (entry.count <= readsPerWindow) {
        entries.delete(reader);
        return true;
      }
    }
    return false;
  }

  return {
    /** True when this read exceeds the reader's budget; over-budget entries are never evicted early. */
    overBudget(reader: string, now = Date.now()): boolean {
      const entry = entries.get(reader);
      if (entry && now - entry.windowStart < WINDOW_MS) {
        entry.count += 1;
        entries.delete(reader);
        entries.set(reader, entry);
        return entry.count > readsPerWindow;
      }
      entries.delete(reader);
      // Every tracked reader is over budget: refuse the newcomer instead of forgetting anyone.
      if (!makeRoom(now)) return true;
      entries.set(reader, { windowStart: now, count: 1 });
      return false;
    },
    reset() {
      entries.clear();
    },
  };
}

const KNOWN_IP_READS_PER_MINUTE = 600;
const UNKNOWN_IP_READS_PER_MINUTE = 120;
const knownIps = createMediaRateLimiter({
  readsPerWindow: KNOWN_IP_READS_PER_MINUTE,
  maxTracked: 10_000,
});
const unknownIps = createMediaRateLimiter({
  readsPerWindow: UNKNOWN_IP_READS_PER_MINUTE,
  maxTracked: 1,
});

/**
 * The end-user IP as Railway's edge reports it. X-Real-IP is set by the edge, whereas the
 * client controls the left of X-Forwarded-For, so only X-Real-IP is trusted. Null when absent
 * or not an IP address.
 */
export function trustedClientIp(headers: Headers): string | null {
  const candidate = headers.get("x-real-ip")?.trim() ?? "";
  return isIP(candidate) === 0 ? null : candidate;
}

/** Count one read for this IP (null = unknown, which shares one tight bucket). */
export function overMediaBudget(ip: string | null): boolean {
  return ip === null
    ? unknownIps.overBudget("unknown")
    : knownIps.overBudget(ip);
}

/** Test seam: forget every counted reader. */
export function resetMediaRateLimit() {
  knownIps.reset();
  unknownIps.reset();
}
