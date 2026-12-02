"use client";

import dynamic from "next/dynamic";
import { MapPin } from "lucide-react";

import {
  WORK_MODE_LABELS,
  type PlaceDto,
  type WorkMode,
} from "~/lib/geo/types";
import type { MapPin as Pin } from "~/lib/geo/map-features";

/** The map loads only when shown; its box has a fixed height so nothing shifts when it arrives. */
const MapCanvas = dynamic(
  () =>
    import("~/components/geo/map-canvas").then((module) => module.MapCanvas),
  {
    ssr: false,
    loading: () => (
      <div className="bg-secondary h-full w-full" aria-hidden="true" />
    ),
  },
);

/** Full-width discovery map for a list of pins (list/map toggle). */
export function DiscoveryMap({ pins }: { pins: Pin[] }) {
  return (
    <div className="border-border relative h-[65vh] min-h-80 w-full border-y-2">
      <MapCanvas pins={pins} />
      {pins.length === 0 && (
        <p className="bg-background/90 text-muted-foreground pointer-events-none absolute inset-x-0 top-0 p-3 text-center text-sm">
          Nothing here has a place on the map yet. Remote work is not drawn.
        </p>
      )}
    </div>
  );
}

/** A detail page's location: label, mode and a small fixed map. Renders nothing for remote work. */
export function PlaceSummary({
  place,
  workMode,
  title,
}: {
  place?: PlaceDto | null;
  workMode?: WorkMode;
  title: string;
}) {
  if (!place) return null;
  return (
    <section aria-label="Location" className="space-y-2">
      <p className="flex items-center gap-1.5 text-sm">
        <MapPin className="size-4 shrink-0" aria-hidden="true" />
        <span>{place.label}</span>
        {workMode && (
          <span className="text-muted-foreground">
            ({WORK_MODE_LABELS[workMode]})
          </span>
        )}
      </p>
      <div className="border-border h-48 w-full border-2 sm:h-64">
        <MapCanvas
          interactive={false}
          pins={[
            {
              id: place.id,
              title,
              latitude: place.latitude,
              longitude: place.longitude,
            },
          ]}
        />
      </div>
    </section>
  );
}
