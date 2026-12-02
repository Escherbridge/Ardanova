const READS_PER_MINUTE_PER_IP = 600;
const WINDOW_MS = 60_000;
const MAX_TRACKED_IPS = 10_000;
const readsByIp = new Map<string, { windowStart: number; count: number }>();

/** In-process fixed window per client IP; the backend enforces the authoritative budget. */
export function overMediaBudget(ip: string, now = Date.now()): boolean {
  const entry = readsByIp.get(ip);
  if (!entry || now - entry.windowStart >= WINDOW_MS) {
    if (readsByIp.size >= MAX_TRACKED_IPS) readsByIp.clear();
    readsByIp.set(ip, { windowStart: now, count: 1 });
    return false;
  }
  entry.count += 1;
  return entry.count > READS_PER_MINUTE_PER_IP;
}

/** Test seam: forget every counted reader. */
export function resetMediaRateLimit() {
  readsByIp.clear();
}
