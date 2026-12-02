"use client";

import { useState } from "react";
import { List, LocateFixed, Map as MapIcon, X } from "lucide-react";

import { Button } from "~/components/ui/button";
import { PlacePicker } from "~/components/geo/place-picker";
import type { DiscoveryView } from "~/components/geo/use-geo-filter";
import {
  EMPTY_GEO_FILTER,
  RADIUS_OPTIONS_KM,
  roundDevicePosition,
  type GeoFilterState,
} from "~/lib/geo/geo-filter";
import { WORK_MODES, WORK_MODE_LABELS, type WorkMode } from "~/lib/geo/types";
import { cn } from "~/lib/utils";

interface GeoFilterBarProps {
  filter: GeoFilterState;
  onFilterChange: (next: GeoFilterState) => void;
  view: DiscoveryView;
  onViewChange: (next: DiscoveryView) => void;
}

const selectClass =
  "bg-card border-border min-h-11 border-2 px-3 py-2 text-sm focus-visible:outline-ring focus-visible:outline-2";

/** Near me / near a place, radius, work mode and the List/Map toggle for a discovery page. */
export function GeoFilterBar({
  filter,
  onFilterChange,
  view,
  onViewChange,
}: GeoFilterBarProps) {
  const [locating, setLocating] = useState(false);
  const [locateError, setLocateError] = useState<string | null>(null);

  const nearMe = () => {
    setLocateError(null);
    if (!("geolocation" in navigator)) {
      setLocateError("This device cannot share its position.");
      return;
    }
    setLocating(true);
    navigator.geolocation.getCurrentPosition(
      (position) => {
        setLocating(false);
        // Rounded to about a kilometre before it is used or put in the address bar.
        onFilterChange({
          ...filter,
          center: {
            lat: roundDevicePosition(position.coords.latitude),
            lng: roundDevicePosition(position.coords.longitude),
            label: "Near me",
          },
        });
      },
      () => {
        setLocating(false);
        setLocateError("Location was not shared. Search for a place instead.");
      },
      { maximumAge: 300_000, timeout: 10_000 },
    );
  };

  return (
    <section
      aria-label="Location filters"
      className="border-border space-y-3 border-b px-4 py-3"
    >
      <div className="flex flex-wrap items-center gap-2">
        <select
          aria-label="Work mode"
          className={selectClass}
          value={filter.workMode ?? ""}
          onChange={(event) =>
            onFilterChange({
              ...filter,
              workMode: (event.target.value || null) as WorkMode | null,
            })
          }
        >
          <option value="">Any work mode</option>
          {WORK_MODES.map((mode) => (
            <option key={mode} value={mode}>
              {WORK_MODE_LABELS[mode]}
            </option>
          ))}
        </select>
        <Button
          type="button"
          variant="outline"
          onClick={nearMe}
          disabled={locating}
        >
          <LocateFixed className="size-4" />
          Near me
        </Button>
        <div
          role="group"
          aria-label="List or map"
          className="border-border ml-auto flex border-2"
        >
          {(["list", "map"] as const).map((option) => (
            <button
              key={option}
              type="button"
              aria-pressed={view === option}
              onClick={() => onViewChange(option)}
              className={cn(
                "flex min-h-11 items-center gap-1.5 px-3 text-sm",
                view === option
                  ? "bg-primary text-primary-foreground"
                  : "hover:bg-secondary",
              )}
            >
              {option === "list" ? (
                <List className="size-4" />
              ) : (
                <MapIcon className="size-4" />
              )}
              {option === "list" ? "List" : "Map"}
            </button>
          ))}
        </div>
      </div>

      {filter.center ? (
        <div className="flex flex-wrap items-center gap-2 text-sm">
          <span className="flex items-center gap-2">
            Within
            <select
              aria-label="Radius"
              className={selectClass}
              value={filter.radiusKm}
              onChange={(event) =>
                onFilterChange({
                  ...filter,
                  radiusKm: Number(event.target.value),
                })
              }
            >
              {RADIUS_OPTIONS_KM.map((km) => (
                <option key={km} value={km}>
                  {km} km
                </option>
              ))}
            </select>
            of {filter.center.label || "the chosen point"}
          </span>
          <label className="flex min-h-11 items-center gap-2">
            <input
              type="checkbox"
              checked={filter.includeRemote}
              onChange={(event) =>
                onFilterChange({
                  ...filter,
                  includeRemote: event.target.checked,
                })
              }
            />
            Include remote
          </label>
          <Button
            type="button"
            variant="ghost"
            onClick={() =>
              onFilterChange({ ...EMPTY_GEO_FILTER, workMode: filter.workMode })
            }
          >
            <X className="size-4" />
            Clear place
          </Button>
        </div>
      ) : (
        <PlacePicker
          id="near-place-search"
          label="Near a place"
          placeholder="Search a city or address"
          onSelect={(place) =>
            onFilterChange({
              ...filter,
              center: {
                lat: place.latitude,
                lng: place.longitude,
                label: place.label.slice(0, 120),
              },
            })
          }
        />
      )}
      {locateError && (
        <p role="alert" className="text-destructive text-sm">
          {locateError}
        </p>
      )}
    </section>
  );
}
