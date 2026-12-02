"use client";

import { useState } from "react";
import { MapPin, Search } from "lucide-react";

import { Button } from "~/components/ui/button";
import { Input } from "~/components/ui/input";
import { api } from "~/trpc/react";
import type { PlaceInput } from "~/lib/geo/types";

interface PlacePickerProps {
  /** Called with the chosen place; the parent decides what to store. */
  onSelect: (place: PlaceInput) => void;
  label?: string;
  placeholder?: string;
  /** Text shown for what is currently chosen, if anything. */
  selectedLabel?: string | null;
  id?: string;
}

/**
 * Place search. Runs on submit, never per keystroke: the geocoding provider forbids autocomplete.
 * Only the typed text leaves the browser, through the BFF.
 */
export function PlacePicker({
  onSelect,
  label = "Place",
  placeholder = "City, address or landmark",
  selectedLabel,
  id = "place-search",
}: PlacePickerProps) {
  const [text, setText] = useState("");
  const [submitted, setSubmitted] = useState("");
  const search = api.place.search.useQuery(
    { q: submitted },
    { enabled: submitted.length >= 3, staleTime: Infinity, retry: false },
  );

  const submit = () => {
    const trimmed = text.trim();
    if (trimmed.length >= 3) setSubmitted(trimmed);
  };

  return (
    <div className="space-y-2">
      <label htmlFor={id} className="block text-sm font-medium">
        {label}
      </label>
      {selectedLabel && (
        <p className="text-muted-foreground flex items-center gap-1.5 text-sm">
          <MapPin className="size-4 shrink-0" aria-hidden="true" />
          <span>{selectedLabel}</span>
        </p>
      )}
      <div className="flex gap-2">
        <Input
          id={id}
          value={text}
          placeholder={placeholder}
          maxLength={120}
          onChange={(event) => setText(event.target.value)}
          onKeyDown={(event) => {
            if (event.key === "Enter") {
              event.preventDefault();
              submit();
            }
          }}
        />
        <Button
          type="button"
          variant="outline"
          onClick={submit}
          disabled={text.trim().length < 3 || search.isFetching}
          aria-label="Search places"
        >
          <Search className="size-4" />
          Search
        </Button>
      </div>
      {search.isError && (
        <p role="alert" className="text-destructive text-sm">
          Place search is unavailable right now. Try again in a moment.
        </p>
      )}
      {search.data && search.data.results.length === 0 && (
        <p className="text-muted-foreground text-sm">No places found.</p>
      )}
      {search.data && search.data.results.length > 0 && (
        <ul className="border-border divide-border divide-y border">
          {search.data.results.map((result) => (
            <li key={`${result.latitude},${result.longitude}`}>
              <button
                type="button"
                className="hover:bg-secondary focus-visible:outline-ring min-h-11 w-full px-3 py-2 text-left text-sm focus-visible:outline-2"
                onClick={() => {
                  onSelect({
                    label: result.label.slice(0, 200),
                    latitude: result.latitude,
                    longitude: result.longitude,
                    locality: result.locality ?? undefined,
                    region: result.region ?? undefined,
                    country: result.country ?? undefined,
                    countryCode: result.countryCode ?? undefined,
                    source: "nominatim",
                  });
                  setSubmitted("");
                  setText("");
                }}
              >
                {result.label}
              </button>
            </li>
          ))}
          <li className="text-muted-foreground px-3 py-1.5 text-xs">
            {search.data.attribution}
          </li>
        </ul>
      )}
    </div>
  );
}
