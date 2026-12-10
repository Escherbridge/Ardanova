"use client";

import { useState } from "react";
import { toast } from "sonner";

import { Button } from "~/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "~/components/ui/card";
import { PlacePicker } from "~/components/geo/place-picker";
import { api } from "~/trpc/react";

const TRAVEL_RADII_KM = [0, 10, 25, 50, 100, 250] as const;

/**
 * A member's optional home area. The server snaps whatever is chosen to a ~4 km cell and keeps only the city-level label,
 * so this is never a precise address; it is not shown to other members.
 */
export function HomeAreaCard() {
  const utils = api.useUtils();
  const area = api.place.myArea.useQuery();
  const [travelRadius, setTravelRadius] = useState<number | null>(null);
  const save = api.place.setMyArea.useMutation({
    onSuccess: () => {
      toast.success("Home area saved");
      void utils.place.myArea.invalidate();
    },
    onError: () => toast.error("Could not save your home area"),
  });

  const radius = travelRadius ?? area.data?.travelRadiusKm ?? 25;

  return (
    <Card>
      <CardHeader>
        <CardTitle className="text-lg">Home area</CardTitle>
      </CardHeader>
      <CardContent className="space-y-4">
        <p className="text-sm">
          {area.data?.place
            ? `Saved as ${area.data.place.label}`
            : "No home area saved."}
        </p>
        <PlacePicker
          id="home-area-search"
          label="City or neighbourhood"
          placeholder="Search a city"
          onSelect={(place) =>
            save.mutate({
              place,
              travelRadiusKm: radius,
            })
          }
        />
        <div>
          <label
            htmlFor="home-area-radius"
            className="mb-1.5 block text-sm font-medium"
          >
            I will travel up to
          </label>
          <select
            id="home-area-radius"
            value={radius}
            onChange={(event) => setTravelRadius(Number(event.target.value))}
            className="bg-card border-border min-h-11 border-2 px-3 py-2 text-sm"
          >
            {TRAVEL_RADII_KM.map((km) => (
              <option key={km} value={km}>
                {km === 0 ? "Not at all" : `${km} km`}
              </option>
            ))}
          </select>
        </div>
        <div className="flex flex-wrap gap-2">
          <Button
            type="button"
            variant="outline"
            disabled={!area.data?.place || save.isPending}
            onClick={() => save.mutate({ place: null, travelRadiusKm: null })}
          >
            Remove home area
          </Button>
          <Button
            type="button"
            disabled={!area.data?.place || save.isPending}
            onClick={() =>
              area.data?.place &&
              save.mutate({
                place: {
                  label: area.data.place.label,
                  latitude: area.data.place.latitude,
                  longitude: area.data.place.longitude,
                  locality: area.data.place.locality ?? undefined,
                  region: area.data.place.region ?? undefined,
                  country: area.data.place.country ?? undefined,
                },
                travelRadiusKm: radius,
              })
            }
          >
            Save travel distance
          </Button>
        </div>
      </CardContent>
    </Card>
  );
}
