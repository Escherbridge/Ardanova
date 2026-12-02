// Minimal tRPC v11 batch caller (superjson envelope) acting as a seeded member via the minted session cookie.

export function createTrpcCaller({ baseUrl, cookieName, fetchImpl = fetch }) {
  const root = baseUrl.replace(/\/$/, "");
  return async function trpc(procedure, kind, input, cookieValue) {
    const query = kind === "query";
    const payload = JSON.stringify({ 0: { json: input ?? null } });
    const url = `${root}/api/trpc/${procedure}?batch=1` + (query ? `&input=${encodeURIComponent(payload)}` : "");
    const res = await fetchImpl(url, {
      method: query ? "GET" : "POST",
      headers: { "content-type": "application/json", cookie: `${cookieName}=${cookieValue}` },
      body: query ? undefined : payload,
      signal: AbortSignal.timeout(30_000),
    });
    const parsed = await res.json().catch(() => null);
    const entry = Array.isArray(parsed) ? parsed[0] : null;
    if (!res.ok || entry?.error) throw new Error(`trpc ${procedure} failed (status ${res.status})`);
    return entry?.result?.data?.json;
  };
}
