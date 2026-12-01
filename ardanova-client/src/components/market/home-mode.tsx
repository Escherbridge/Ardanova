"use client";

import {
  useCallback,
  useEffect,
  useLayoutEffect,
  useRef,
  useSyncExternalStore,
} from "react";

import { handleTabListKeyDown } from "~/lib/accessibility";
import { cn } from "~/lib/utils";
import { api } from "~/trpc/react";

import { DEFAULT_MARKET_QUERY, marketInput } from "./use-market-pages";

export type HomeMode = "feed" | "market";

export const HOME_MODES: ReadonlyArray<{ mode: HomeMode; label: string }> = [
  { mode: "feed", label: "Feed" },
  { mode: "market", label: "Market" },
];

const STORAGE_KEY = "ardanova.home.mode";
const PREFETCH_FRESH_MS = 30_000;

const listeners = new Set<() => void>();
const notifyUrlChange = () => listeners.forEach((listener) => listener());

function subscribeToUrl(listener: () => void) {
  listeners.add(listener);
  window.addEventListener("popstate", listener);
  return () => {
    listeners.delete(listener);
    window.removeEventListener("popstate", listener);
  };
}

/** The mode a URL names, or null when it names none (then the remembered choice applies). */
function modeInSearch(search: string): HomeMode | null {
  const mode = new URLSearchParams(search).get("mode");
  return mode === "feed" || mode === "market" ? mode : null;
}

function readRemembered(): HomeMode | null {
  try {
    const stored = window.localStorage.getItem(STORAGE_KEY);
    return stored === "feed" || stored === "market" ? stored : null;
  } catch {
    return null;
  }
}

function remember(mode: HomeMode) {
  try {
    window.localStorage.setItem(STORAGE_KEY, mode);
  } catch {
    // Private mode or blocked storage: the URL still carries the choice.
  }
}

function writeUrl(mode: HomeMode, method: "pushState" | "replaceState") {
  const url = new URL(window.location.href);
  url.searchParams.set("mode", mode);
  window.history[method](null, "", url);
  notifyUrlChange();
}

/**
 * Home's Feed | Market mode. The URL (`?mode=`) is the state, so it survives reload and the back button and can be
 * shared; localStorage only fills in when the URL names no mode. History API per the Next.js guide: Next syncs
 * pushState into `useSearchParams`, and the external store here keeps this hook in step with it.
 */
export function useHomeMode() {
  const search = useSyncExternalStore(
    subscribeToUrl,
    () => window.location.search,
    () => "",
  );
  const mode = modeInSearch(search) ?? "feed";
  const utils = api.useUtils();

  // A URL with no mode inherits the last choice on this browser; one with a mode is never overridden.
  useEffect(() => {
    if (modeInSearch(window.location.search)) return;
    const remembered = readRemembered();
    if (remembered === "market") writeUrl("market", "replaceState");
  }, []);

  const selectMode = useCallback((next: HomeMode) => {
    const named = modeInSearch(window.location.search);
    if (named === next) return;
    remember(next);
    // Naming the mode already in effect is not a new place to go back to.
    writeUrl(
      next,
      named === null && next === "feed" ? "replaceState" : "pushState",
    );
  }, []);

  /** Warm the market's first page before the click; feed is always mounted, so it needs no prefetch. */
  const prefetchMarket = useCallback(() => {
    void utils.market.getPage.prefetchInfinite(
      marketInput(DEFAULT_MARKET_QUERY),
      { staleTime: PREFETCH_FRESH_MS },
    );
  }, [utils]);

  useModeScroll(mode);

  return { mode, selectMode, prefetchMarket };
}

/** Each mode keeps its own scroll position: tracked while shown, restored when it comes back. */
function useModeScroll(mode: HomeMode) {
  const positions = useRef<Partial<Record<HomeMode, number>>>({});

  useLayoutEffect(() => {
    const saved = positions.current[mode];
    if (saved !== undefined) window.scrollTo(0, saved);
    const track = () => {
      positions.current[mode] = window.scrollY;
    };
    window.addEventListener("scroll", track, { passive: true });
    return () => window.removeEventListener("scroll", track);
  }, [mode]);
}

/** The two-option control at the top of Home's main column: a real tablist, arrow keys move and select. */
export function HomeModeSwitch({
  mode,
  onSelect,
  onIntent,
}: {
  mode: HomeMode;
  onSelect: (mode: HomeMode) => void;
  /** Pointer or focus arrived on a mode other than the current one. */
  onIntent: (mode: HomeMode) => void;
}) {
  return (
    <div
      role="tablist"
      aria-label="Home view"
      onKeyDown={handleTabListKeyDown}
      className="border-foreground flex border-b-2"
    >
      {HOME_MODES.map((option) => {
        const selected = option.mode === mode;
        return (
          <button
            key={option.mode}
            type="button"
            role="tab"
            id={`home-mode-tab-${option.mode}`}
            aria-selected={selected}
            aria-controls={`home-mode-panel-${option.mode}`}
            tabIndex={selected ? 0 : -1}
            onClick={() => onSelect(option.mode)}
            onPointerEnter={() => !selected && onIntent(option.mode)}
            onFocus={() => !selected && onIntent(option.mode)}
            className={cn(
              "focus-visible:outline-ring min-h-11 px-5 text-sm font-semibold focus-visible:outline-3 focus-visible:-outline-offset-3",
              selected
                ? "bg-foreground text-background"
                : "text-muted-foreground hover:bg-secondary hover:text-foreground",
            )}
          >
            {option.label}
          </button>
        );
      })}
    </div>
  );
}
