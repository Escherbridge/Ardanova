/** Event times: an event stores one instant (UTC) plus the organiser's IANA zone; viewers see their own zone. */

const LEGACY_ZONE_LABELS: Record<string, string> = {
  EST: "America/New_York",
  PST: "America/Los_Angeles",
  CET: "Europe/Paris",
  IST: "Asia/Kolkata",
  JST: "Asia/Tokyo",
};

/** The IANA zone for a form value (older rows and forms used abbreviations), or null when it is not a real zone. */
export function resolveEventZone(value: string): string | null {
  const zone = LEGACY_ZONE_LABELS[value] ?? value;
  try {
    new Intl.DateTimeFormat("en-US", { timeZone: zone });
    return zone;
  } catch {
    return null;
  }
}

/** Milliseconds the zone's wall clock is ahead of UTC at this instant. */
function zoneOffsetMs(instantMs: number, zone: string): number {
  const parts = Object.fromEntries(
    new Intl.DateTimeFormat("en-US", {
      timeZone: zone,
      hourCycle: "h23",
      year: "numeric",
      month: "numeric",
      day: "numeric",
      hour: "numeric",
      minute: "numeric",
      second: "numeric",
    })
      .formatToParts(new Date(instantMs))
      .map((part) => [part.type, Number(part.value)]),
  ) as Record<string, number>;
  const wallAsUtc = Date.UTC(
    parts.year,
    parts.month - 1,
    parts.day,
    parts.hour,
    parts.minute,
    parts.second,
  );
  return wallAsUtc - Math.floor(instantMs / 1000) * 1000;
}

/** The instant a wall-clock date and time (YYYY-MM-DD, HH:mm) names in an IANA zone; independent of the process zone. */
export function wallTimeToInstant(
  date: string,
  time: string,
  zone: string,
): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/u.exec(date);
  const clock = /^(\d{2}):(\d{2})(?::(\d{2}))?$/u.exec(time);
  if (!match || !clock) throw new RangeError("Enter a valid date and time.");
  const wallMs = Date.UTC(
    Number(match[1]),
    Number(match[2]) - 1,
    Number(match[3]),
    Number(clock[1]),
    Number(clock[2]),
    Number(clock[3] ?? 0),
  );
  // Offset at the guess, then again at the corrected instant (handles a DST edge between the two).
  let instant = wallMs - zoneOffsetMs(wallMs, zone);
  instant = wallMs - zoneOffsetMs(instant, zone);
  return new Date(instant).toISOString();
}

/** "Wednesday, March 10, 2027, 10:00 AM - 12:00 PM MST" in the viewer's own zone. */
export function formatEventRange(
  startIso: string,
  endIso: string,
  locale?: string,
  timeZone?: string,
): string {
  const start = new Date(startIso);
  const end = new Date(endIso);
  const day = start.toLocaleDateString(locale, {
    weekday: "long",
    day: "numeric",
    month: "long",
    year: "numeric",
    timeZone,
  });
  const clock = { hour: "numeric", minute: "2-digit", timeZone } as const;
  return `${day}, ${start.toLocaleTimeString(locale, clock)} - ${end.toLocaleTimeString(locale, { ...clock, timeZoneName: "short" })}`;
}

/** The viewer-zone calendar day of an instant, as YYYY-MM-DD. */
export function localDateKey(instant: Date, timeZone?: string): string {
  const parts = new Intl.DateTimeFormat("en-CA", {
    timeZone,
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
  }).format(instant);
  return parts;
}

/** The viewer's short zone name at an instant, such as "MST". */
export function viewerZoneName(
  instant: Date,
  locale?: string,
  timeZone?: string,
): string {
  return (
    new Intl.DateTimeFormat(locale, { timeZone, timeZoneName: "short" })
      .formatToParts(instant)
      .find((part) => part.type === "timeZoneName")?.value ?? ""
  );
}

const COMMON_ZONES = [
  "UTC",
  "America/Los_Angeles",
  "America/Denver",
  "America/Chicago",
  "America/New_York",
  "America/Sao_Paulo",
  "Europe/London",
  "Europe/Paris",
  "Africa/Lagos",
  "Asia/Dubai",
  "Asia/Kolkata",
  "Asia/Singapore",
  "Asia/Tokyo",
  "Australia/Sydney",
];

/** The organiser's own zone first, then common ones; never contains an empty entry. */
export function eventZoneOptions(ownZone: string): readonly string[] {
  if (!ownZone || COMMON_ZONES.includes(ownZone)) return COMMON_ZONES;
  return [ownZone, ...COMMON_ZONES];
}

/** The browser's zone when it is a real IANA zone, otherwise UTC. */
export function browserZone(): string {
  try {
    const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
    return zone && resolveEventZone(zone) ? zone : "UTC";
  } catch {
    return "UTC";
  }
}
