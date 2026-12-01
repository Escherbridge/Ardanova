"use client";

import { useEffect, useRef } from "react";

const COMPOSE_EVENT = "ardanova:compose";

export interface ComposeRequest {
  /** Opens on the member introduction instead of an update. */
  introduction?: boolean;
}

// A request made while no composer is mounted (the bottom bar's Post from another page); the next mount takes it.
let unclaimedRequest: ComposeRequest | null = null;

/** Asks the composer to open and take focus now, or on mount if it is not on screen yet (Home's empty state, the intro card, the bottom bar's Post). */
export function requestCompose(request: ComposeRequest = {}) {
  unclaimedRequest = request;
  window.dispatchEvent(new CustomEvent(COMPOSE_EVENT, { detail: request }));
}

/** Calls `onRequest` for `requestCompose` (also one made before mount) and for a `#compose` URL, on mount and on every hash change. */
export function useComposeRequests(
  onRequest: (request: ComposeRequest) => void,
) {
  const latest = useRef(onRequest);
  useEffect(() => {
    latest.current = onRequest;
  });
  useEffect(() => {
    const fromEvent = (event: Event) => {
      unclaimedRequest = null;
      latest.current((event as CustomEvent<ComposeRequest>).detail ?? {});
    };
    const fromHash = () => {
      if (window.location.hash === "#compose") latest.current({});
    };
    window.addEventListener(COMPOSE_EVENT, fromEvent);
    window.addEventListener("hashchange", fromHash);
    fromHash();
    if (unclaimedRequest) {
      const waiting = unclaimedRequest;
      unclaimedRequest = null;
      latest.current(waiting);
    }
    return () => {
      window.removeEventListener(COMPOSE_EVENT, fromEvent);
      window.removeEventListener("hashchange", fromHash);
    };
  }, []);
}
