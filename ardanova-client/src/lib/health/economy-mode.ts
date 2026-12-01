/** What the product may tell a visitor about the value in it; only "live" removes the notice. */
export type EconomyMode = "simulated" | "testnet" | "live";

type EconomyFetch = (input: URL, init: RequestInit) => Promise<Response>;

/**
 * Reads the backend's anonymous /health `economy` field. Deny by default: anything that is not an
 * unmistakable "testnet" or "live" with no mismatch (unreadable, malformed, disabled, unknown) is "simulated".
 */
export async function readEconomyMode(
  apiUrl: string | undefined,
  options: { timeoutMs?: number; fetchImpl?: EconomyFetch } = {},
): Promise<EconomyMode> {
  if (!apiUrl) return "simulated";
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
    if (!response.ok) return "simulated";
    const body = (await response.json()) as {
      economy?: unknown;
      mismatch?: unknown;
    };
    if (body.mismatch === true) return "simulated";
    return body.economy === "live" || body.economy === "testnet"
      ? body.economy
      : "simulated";
  } catch {
    return "simulated";
  } finally {
    clearTimeout(timeoutId);
  }
}
