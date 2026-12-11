"use client";

import "maplibre-gl/dist/maplibre-gl.css";
import { useEffect, useRef } from "react";
import {
  Map as MapLibreMap,
  NavigationControl,
  Popup,
  type GeoJSONSource,
} from "maplibre-gl";

import {
  DEFAULT_MAP_STYLE_URL,
  boundsOf,
  toFeatureCollection,
  type MapPin,
} from "~/lib/geo/map-features";

interface MapCanvasProps {
  pins: MapPin[];
  /** A single fixed pin (detail pages) is not clustered or interactive. */
  interactive?: boolean;
  className?: string;
}

const SOURCE = "pins";

/** MapLibre GL canvas: clustered pins with a popup link; attribution comes from the tile style and is always shown. */
export function MapCanvas({
  pins,
  interactive = true,
  className,
}: MapCanvasProps) {
  const container = useRef<HTMLDivElement>(null);
  const mapRef = useRef<MapLibreMap | null>(null);
  const pinsRef = useRef(pins);
  pinsRef.current = pins;

  useEffect(() => {
    if (!container.current) return;
    const map = new MapLibreMap({
      container: container.current,
      style: process.env.NEXT_PUBLIC_MAP_STYLE_URL ?? DEFAULT_MAP_STYLE_URL,
      center: [0, 20],
      zoom: 1,
      interactive,
      // Two-finger pan on touch and ctrl+scroll on desktop, so a full-width map never traps page scroll.
      cooperativeGestures: interactive,
      attributionControl: { compact: false },
    });
    mapRef.current = map;
    if (interactive)
      map.addControl(new NavigationControl({ showCompass: false }));

    map.on("load", () => {
      map.addSource(SOURCE, {
        type: "geojson",
        data: toFeatureCollection(pinsRef.current),
        cluster: interactive,
        clusterRadius: 50,
        clusterMaxZoom: 13,
      });
      map.addLayer({
        id: "clusters",
        type: "circle",
        source: SOURCE,
        filter: ["has", "point_count"],
        paint: {
          "circle-color": "#e11d48",
          "circle-radius": ["step", ["get", "point_count"], 16, 10, 22, 50, 28],
          "circle-stroke-width": 2,
          "circle-stroke-color": "#ffffff",
        },
      });
      map.addLayer({
        id: "cluster-count",
        type: "symbol",
        source: SOURCE,
        filter: ["has", "point_count"],
        layout: {
          "text-field": ["get", "point_count_abbreviated"],
          "text-font": ["Noto Sans Bold"],
          "text-size": 13,
        },
        paint: { "text-color": "#ffffff" },
      });
      map.addLayer({
        id: "pin",
        type: "circle",
        source: SOURCE,
        filter: ["!", ["has", "point_count"]],
        paint: {
          "circle-color": "#0891b2",
          "circle-radius": 9,
          "circle-stroke-width": 2,
          "circle-stroke-color": "#ffffff",
        },
      });
      fit(map, pinsRef.current, interactive);

      map.on("click", "clusters", (event) => {
        const feature = event.features?.[0];
        const props: Record<string, unknown> | undefined = feature?.properties;
        const clusterId =
          typeof props?.cluster_id === "number" ? props.cluster_id : undefined;
        const source = map.getSource<GeoJSONSource>(SOURCE);
        if (!source) return;
        if (clusterId === undefined || feature?.geometry.type !== "Point")
          return;
        const [longitude, latitude] = feature.geometry.coordinates;
        if (typeof longitude !== "number" || typeof latitude !== "number")
          return;
        void source.getClusterExpansionZoom(clusterId).then((zoom) => {
          map.easeTo({ center: [longitude, latitude], zoom });
        });
      });
      map.on("click", "pin", (event) => {
        const feature = event.features?.[0];
        if (feature?.geometry.type !== "Point") return;
        const [longitude, latitude] = feature.geometry.coordinates;
        if (typeof longitude !== "number" || typeof latitude !== "number")
          return;
        // Built from text nodes: a title is user content and never becomes markup.
        const props: Record<string, unknown> | undefined = feature.properties;
        const body = document.createElement("div");
        const title = typeof props?.title === "string" ? props.title : "";
        const href = typeof props?.href === "string" ? props.href : "";
        if (href.startsWith("/")) {
          const link = document.createElement("a");
          link.href = href;
          link.textContent = title;
          link.style.fontWeight = "600";
          body.appendChild(link);
        } else {
          body.textContent = title;
        }
        new Popup({ closeButton: true })
          .setLngLat([longitude, latitude])
          .setDOMContent(body)
          .addTo(map);
      });
      for (const layer of ["clusters", "pin"]) {
        map.on("mouseenter", layer, () => {
          map.getCanvas().style.cursor = "pointer";
        });
        map.on("mouseleave", layer, () => {
          map.getCanvas().style.cursor = "";
        });
      }
    });

    return () => {
      map.remove();
      mapRef.current = null;
    };
  }, [interactive]);

  useEffect(() => {
    const map = mapRef.current;
    const source = map?.getSource<GeoJSONSource>(SOURCE);
    if (!map || !source) return;
    source.setData(toFeatureCollection(pins));
    fit(map, pins, interactive);
  }, [pins, interactive]);

  return (
    <div
      ref={container}
      role="region"
      aria-label="Map"
      className={className ?? "h-full w-full"}
    />
  );
}

function fit(map: MapLibreMap, pins: MapPin[], interactive: boolean) {
  const bounds = boundsOf(pins);
  if (!bounds) return;
  const [west, south, east, north] = bounds;
  if (west === east && south === north) {
    map.jumpTo({ center: [west, south], zoom: interactive ? 11 : 13 });
    return;
  }
  map.fitBounds(
    [
      [west, south],
      [east, north],
    ],
    { padding: 48, maxZoom: 13, duration: 0 },
  );
}
