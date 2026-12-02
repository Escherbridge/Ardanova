import type { PlaceDto } from "./types";

/** One pin on a discovery or detail map. */
export interface MapPin {
  id: string;
  title: string;
  href?: string;
  latitude: number;
  longitude: number;
}

/** Items that carry a place become pins; items without one (remote work) have nowhere to be drawn. */
export function pinsFromItems<T>(
  items: readonly T[],
  describe: (item: T) => {
    id: string;
    title: string;
    href?: string;
    place?: PlaceDto | null;
  },
): MapPin[] {
  const pins: MapPin[] = [];
  for (const item of items) {
    const { id, title, href, place } = describe(item);
    if (!place) continue;
    pins.push({
      id,
      title,
      href,
      latitude: place.latitude,
      longitude: place.longitude,
    });
  }
  return pins;
}

/** GeoJSON the map clusters. Longitude first, as GeoJSON requires. */
export function toFeatureCollection(pins: readonly MapPin[]) {
  return {
    type: "FeatureCollection" as const,
    features: pins.map((pin) => ({
      type: "Feature" as const,
      geometry: {
        type: "Point" as const,
        coordinates: [pin.longitude, pin.latitude] as [number, number],
      },
      properties: { id: pin.id, title: pin.title, href: pin.href ?? "" },
    })),
  };
}

/** [west, south, east, north] around all pins, or null when there are none. */
export function boundsOf(
  pins: readonly MapPin[],
): [number, number, number, number] | null {
  if (pins.length === 0) return null;
  let west = Infinity;
  let south = Infinity;
  let east = -Infinity;
  let north = -Infinity;
  for (const pin of pins) {
    west = Math.min(west, pin.longitude);
    east = Math.max(east, pin.longitude);
    south = Math.min(south, pin.latitude);
    north = Math.max(north, pin.latitude);
  }
  return [west, south, east, north];
}

/** The tile style: OpenFreeMap by default (free, no key, attribution carried by the style); override per deployment. */
export const DEFAULT_MAP_STYLE_URL =
  "https://tiles.openfreemap.org/styles/positron";
