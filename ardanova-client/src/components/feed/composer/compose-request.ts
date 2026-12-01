"use client";

import { useEffect, useRef } from "react";

const COMPOSE_EVENT = "ardanova:compose";

export interface ComposeRequest {
  /** Opens on the member introduction instead of an update. */
  introduction?: boolean;
}

/** Asks the mounted composer to open and take focus (Home's empty state, the intro card). */
export function requestCompose(request: ComposeRequest = {}) {
  window.dispatchEvent(new CustomEvent(COMPOSE_EVENT, { detail: request }));
}

/** Calls `onRequest` for `requestCompose` and for a `#compose` URL, on mount and on every hash change. */
export function useComposeRequests(
  onRequest: (request: ComposeRequest) => void,
) {
  const latest = useRef(onRequest);
  useEffect(() => {
    latest.current = onRequest;
  });
  useEffect(() => {
    const fromEvent = (event: Event) =>
      latest.current((event as CustomEvent<ComposeRequest>).detail ?? {});
    const fromHash = () => {
      if (window.location.hash === "#compose") latest.current({});
    };
    window.addEventListener(COMPOSE_EVENT, fromEvent);
    window.addEventListener("hashchange", fromHash);
    fromHash();
    return () => {
      window.removeEventListener(COMPOSE_EVENT, fromEvent);
      window.removeEventListener("hashchange", fromHash);
    };
  }, []);
}
