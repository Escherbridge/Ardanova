export type EconomyMode = "simulated" | "live" | "unknown";

type EconomyFetch = (input: URL, init: RequestInit) => Promise<Response>;

/** Reads the backend's anonymous /health `economy` field; anything unreadable is "unknown". */
export async function readEconomyMode(
  apiUrl: string | undefined,
  options: { timeoutMs?: number; fetchImpl?: EconomyFetch } = {},
): Promise<EconomyMode> {
  if (!apiUrl) return "unknown";
  const controller = new AbortController();
  const timeoutId = setTimeout(
    () => controller.abort(),
    options.timeoutMs ?? 1_500,
  );
  try {
    const response = await (options.fetchImpl ?? fetch)(
      new URL("/health", apiUrl),
      {
        headers: { Accept: "application/json" },
        cache: "no-store",
        signal: controller.signal,
      },
    );
    if (!response.ok) return "unknown";
    const body = (await response.json()) as { economy?: unknown };
    // "disabled" and any unrecognised value make no claim either way.
    return body.economy === "simulated" || body.economy === "live"
      ? body.economy
      : "unknown";
  } catch {
    return "unknown";
  } finally {
    clearTimeout(timeoutId);
  }
}
