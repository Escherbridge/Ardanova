import type { NearInput } from "./types";

/** The BFF's near parameters: lat, lng, radiusKm, includeRemote, workMode. A radius without a centre is dropped. */
export function nearQueryEntries(near?: NearInput): Record<string, string> {
  const entries: Record<string, string> = {};
  if (!near) return entries;
  if (near.lat !== undefined && near.lng !== undefined) {
    entries.lat = String(near.lat);
    entries.lng = String(near.lng);
    if (near.radiusKm !== undefined) entries.radiusKm = String(near.radiusKm);
    if (near.includeRemote !== undefined)
      entries.includeRemote = String(near.includeRemote);
  }
  if (near.workMode) entries.workMode = near.workMode;
  return entries;
}

export function appendNear(params: URLSearchParams, near?: NearInput): void {
  for (const [key, value] of Object.entries(nearQueryEntries(near)))
    params.set(key, value);
}
