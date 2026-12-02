const DEFAULT_SIGNED_IN_DESTINATION = "/dashboard";
export const ARDANOVA_REQUEST_PATH_HEADER = "x-ardanova-request-path";

/** Set by middleware on signed-out-eligible GET /projects only. */
export const PROJECTS_EXPLAINER_HEADER = "x-ardanova-projects-explainer";

/** The public explainer is the exact projects index, and only for GET. */
export function requestsProjectsExplainer(
  method: string,
  pathname: string,
): boolean {
  return method === "GET" && pathname === "/projects";
}

/** Drops the one-time `link_code` so it never reaches a sign-in URL. */
export function withoutLinkCode(path: string): string {
  const parsed = new URL(path, "https://ardanova.local");
  if (!parsed.searchParams.has("link_code")) return path;
  parsed.searchParams.delete("link_code");
  return `${parsed.pathname}${parsed.search}${parsed.hash}`;
}

export function normalizeInternalCallbackUrl(
  value: string | string[] | undefined,
  fallback = DEFAULT_SIGNED_IN_DESTINATION,
): string {
  const candidate = Array.isArray(value) ? value[0] : value;
  if (
    !candidate ||
    !candidate.startsWith("/") ||
    candidate.startsWith("//") ||
    candidate.includes("\\") ||
    /[\u0000-\u001f\u007f]/u.test(candidate)
  ) {
    return fallback;
  }

  try {
    const parsed = new URL(candidate, "https://ardanova.local");
    if (parsed.origin !== "https://ardanova.local") return fallback;
    return withoutLinkCode(`${parsed.pathname}${parsed.search}${parsed.hash}`);
  } catch {
    return fallback;
  }
}

export function buildSignInHref(
  callbackUrl: string,
  options: { mode?: "signup" } = {},
): string {
  const params = new URLSearchParams();
  if (options.mode) params.set("mode", options.mode);
  params.set("callbackUrl", normalizeInternalCallbackUrl(callbackUrl));
  return `/auth/signin?${params.toString()}`;
}

export function normalizeInternalReturnTo(
  value: string | string[] | undefined,
  currentPath = "/settings/verification",
): string | null {
  const normalized = normalizeInternalCallbackUrl(value, "");
  if (!normalized) return null;

  const parsed = new URL(normalized, "https://ardanova.local");
  return parsed.pathname === currentPath ? null : normalized;
}
