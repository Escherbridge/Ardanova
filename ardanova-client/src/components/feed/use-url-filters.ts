"use client";

import { useCallback, useMemo, useSyncExternalStore } from "react";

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

export interface UrlFilterChange {
  /** `replace` for typing (no history entry per keystroke); the default pushes one place to go Back to. */
  replace?: boolean;
}

/**
 * A list page's filters kept in the URL (`?status=REVIEW&q=roof`), so reload, Back and a shared link keep them.
 * A value equal to its default is left out of the URL. `defaults` must be a stable (module-level) object.
 * Server and first client render read the defaults; the URL is read after hydration (as `useFeedFilters` does).
 */
export function useUrlFilters<Key extends string>(
  defaults: Readonly<Record<Key, string>>,
) {
  const search = useSyncExternalStore(
    subscribeToUrl,
    () => window.location.search,
    () => "",
  );
  const values = useMemo(() => {
    const params = new URLSearchParams(search);
    const keys = Object.keys(defaults) as Key[];
    return Object.fromEntries(
      keys.map((key) => [key, params.get(key) ?? defaults[key]]),
    ) as Record<Key, string>;
  }, [search, defaults]);

  const set = useCallback(
    (patch: Partial<Record<Key, string>>, change?: UrlFilterChange) => {
      const url = new URL(window.location.href);
      for (const [key, value] of Object.entries<string | undefined>(patch)) {
        if (!value || value === defaults[key as Key]) {
          url.searchParams.delete(key);
        } else {
          url.searchParams.set(key, value);
        }
      }
      if (change?.replace) window.history.replaceState(null, "", url);
      else window.history.pushState(null, "", url);
      notifyUrlChange();
    },
    [defaults],
  );

  /** One step back to the defaults for `keys` (every key when omitted). */
  const reset = useCallback(
    (keys: readonly Key[] = Object.keys(defaults) as Key[]) =>
      set(
        Object.fromEntries(keys.map((key) => [key, defaults[key]])) as Partial<
          Record<Key, string>
        >,
      ),
    [defaults, set],
  );

  return { values, set, reset };
}
