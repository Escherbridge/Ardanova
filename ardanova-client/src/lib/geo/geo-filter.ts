import { type NearInput, type WorkMode, WORK_MODES } from "./types";

export const RADIUS_OPTIONS_KM = [10, 25, 50, 100, 250] as const;
export const DEFAULT_RADIUS_KM = 25;

/** The discovery filter as the person sees it; lives in the address bar so a view can be shared. */
export interface GeoFilterState {
  center: { lat: number; lng: number; label: string } | null;
  radiusKm: number;
  workMode: WorkMode | null;
  includeRemote: boolean;
}

export const EMPTY_GEO_FILTER: GeoFilterState = {
  center: null,
  radiusKm: DEFAULT_RADIUS_KM,
  workMode: null,
  includeRemote: true,
};

/** A device position is rounded to about a kilometre before it is used for anything. */
export function roundDevicePosition(value: number): number {
  return Math.round(value * 100) / 100;
}

function finiteInRange(raw: string | null, min: number, max: number) {
  if (raw === null || raw.trim() === "") return null;
  const value = Number(raw);
  return Number.isFinite(value) && value >= min && value <= max ? value : null;
}

export function readGeoFilter(search: string): GeoFilterState {
  const params = new URLSearchParams(search);
  const lat = finiteInRange(params.get("lat"), -90, 90);
  const lng = finiteInRange(params.get("lng"), -180, 180);
  const radius = finiteInRange(params.get("radius"), 1, 500);
  const mode = params.get("mode");
  return {
    center:
      lat !== null && lng !== null
        ? { lat, lng, label: (params.get("place") ?? "").slice(0, 120) }
        : null,
    radiusKm: radius ?? DEFAULT_RADIUS_KM,
    workMode: WORK_MODES.find((candidate) => candidate === mode) ?? null,
    includeRemote: params.get("remote") !== "0",
  };
}

/** The address-bar query for a filter, merged over `base` so unrelated parameters survive. */
export function writeGeoFilter(base: string, filter: GeoFilterState): string {
  const params = new URLSearchParams(base);
  for (const key of ["lat", "lng", "place", "radius", "mode", "remote"])
    params.delete(key);
  if (filter.center) {
    params.set("lat", String(filter.center.lat));
    params.set("lng", String(filter.center.lng));
    if (filter.center.label) params.set("place", filter.center.label);
    if (filter.radiusKm !== DEFAULT_RADIUS_KM)
      params.set("radius", String(filter.radiusKm));
    if (!filter.includeRemote) params.set("remote", "0");
  }
  if (filter.workMode) params.set("mode", filter.workMode);
  return params.toString();
}

/** What the list queries take: no centre means no location filter, only the optional work mode. */
export function geoFilterToInput(filter: GeoFilterState): NearInput {
  const input: NearInput = {};
  if (filter.workMode) input.workMode = filter.workMode;
  if (filter.center) {
    input.lat = filter.center.lat;
    input.lng = filter.center.lng;
    input.radiusKm = filter.radiusKm;
    input.includeRemote = filter.includeRemote;
  }
  return input;
}

export function isGeoFilterActive(filter: GeoFilterState): boolean {
  return filter.center !== null || filter.workMode !== null;
}
