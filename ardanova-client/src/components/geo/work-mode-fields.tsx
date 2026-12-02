"use client";

import { PlacePicker } from "~/components/geo/place-picker";
import {
  WORK_MODES,
  WORK_MODE_LABELS,
  type PlaceDto,
  type PlaceInput,
  type WorkMode,
} from "~/lib/geo/types";

export interface WorkModeValue {
  workMode: WorkMode;
  place: PlaceInput | null;
}

interface WorkModeFieldsProps {
  value: WorkModeValue;
  onChange: (next: WorkModeValue) => void;
  /** The place already saved on the record, shown until a new one is picked. */
  savedPlace?: PlaceDto | null;
  idPrefix?: string;
}

/** Work mode plus, for on-site and hybrid, the place search: one drop-in for every create and edit form. */
export function WorkModeFields({
  value,
  onChange,
  savedPlace,
  idPrefix = "work",
}: WorkModeFieldsProps) {
  const needsPlace = value.workMode !== "REMOTE";
  return (
    <div className="space-y-3">
      <div>
        <label
          htmlFor={`${idPrefix}-mode`}
          className="mb-1.5 block text-sm font-medium"
        >
          Where is the work?
        </label>
        <select
          id={`${idPrefix}-mode`}
          value={value.workMode}
          onChange={(event) =>
            onChange({
              workMode: event.target.value as WorkMode,
              place: event.target.value === "REMOTE" ? null : value.place,
            })
          }
          className="bg-card border-border min-h-11 w-full border-2 px-3 py-2 text-sm"
        >
          {WORK_MODES.map((mode) => (
            <option key={mode} value={mode}>
              {WORK_MODE_LABELS[mode]}
            </option>
          ))}
        </select>
      </div>
      {needsPlace && (
        <PlacePicker
          id={`${idPrefix}-place`}
          selectedLabel={value.place?.label ?? savedPlace?.label ?? null}
          onSelect={(place) => onChange({ ...value, place })}
        />
      )}
    </div>
  );
}

/** What a form submits for a WorkModeValue: remote sends no place; on-site and hybrid send the picked one. */
export function workModePayload(value: WorkModeValue) {
  return {
    workMode: value.workMode,
    place: value.workMode === "REMOTE" ? undefined : (value.place ?? undefined),
  };
}
