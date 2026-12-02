"use client";

import { useCallback, useEffect, useState } from "react";

import {
  EMPTY_GEO_FILTER,
  geoFilterToInput,
  isGeoFilterActive,
  readGeoFilter,
  writeGeoFilter,
  type GeoFilterState,
} from "~/lib/geo/geo-filter";

export type DiscoveryView = "list" | "map";

function replaceQuery(query: URLSearchParams) {
  window.history.replaceState(
    null,
    "",
    query.size > 0 ? `?${query.toString()}` : window.location.pathname,
  );
}

/**
 * The discovery location filter and List/Map toggle. State lives in the address bar (read after hydration,
 * written with replaceState) so no Suspense boundary is needed and a view can be shared.
 */
export function useGeoFilter() {
  const [filter, setFilterState] = useState<GeoFilterState>(EMPTY_GEO_FILTER);
  const [view, setViewState] = useState<DiscoveryView>("list");

  useEffect(() => {
    setFilterState(readGeoFilter(window.location.search));
    setViewState(
      new URLSearchParams(window.location.search).get("view") === "map"
        ? "map"
        : "list",
    );
  }, []);

  const setFilter = useCallback((next: GeoFilterState) => {
    setFilterState(next);
    replaceQuery(
      new URLSearchParams(
        writeGeoFilter(window.location.search.replace(/^\?/, ""), next),
      ),
    );
  }, []);

  const setView = useCallback((next: DiscoveryView) => {
    setViewState(next);
    const query = new URLSearchParams(window.location.search);
    if (next === "map") query.set("view", "map");
    else query.delete("view");
    replaceQuery(query);
  }, []);

  return {
    filter,
    setFilter,
    view,
    setView,
    input: geoFilterToInput(filter),
    active: isGeoFilterActive(filter),
  };
}
