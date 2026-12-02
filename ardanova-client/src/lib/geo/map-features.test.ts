import { describe, expect, it } from "vitest";
import { boundsOf, pinsFromItems, toFeatureCollection } from "./map-features";

const place = (latitude: number, longitude: number) => ({
  id: "p",
  label: "x",
  latitude,
  longitude,
});

describe("map pins", () => {
  it("draws only items that have a place, longitude first", () => {
    const pins = pinsFromItems(
      [
        { id: "a", title: "On site", place: place(39.74, -104.99) },
        { id: "b", title: "Remote", place: null },
      ],
      (item) => item,
    );
    expect(pins.map((pin) => pin.id)).toEqual(["a"]);
    expect(toFeatureCollection(pins).features[0]?.geometry.coordinates).toEqual(
      [-104.99, 39.74],
    );
  });

  it("frames every pin and has no frame for none", () => {
    expect(
      boundsOf([
        { id: "a", title: "", latitude: 10, longitude: 20 },
        { id: "b", title: "", latitude: 12, longitude: 18 },
      ]),
    ).toEqual([18, 10, 20, 12]);
    expect(boundsOf([])).toBeNull();
  });
});
