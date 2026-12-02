// Study target constants + the public guard check shared by adapter.mjs and the AZOA runner.
export const BASE = "https://ardanova-client-production.up.railway.app";
export const GUARD_FIELD = "deploymentKey";
export const GUARD_VALUE = "qa-ardanova-a876ca12";
export const SESSION_COOKIE_NAME = "__Secure-authjs.session-token";
// AZOA test node the BFF talks to (its Azoa__BaseUrl value); override with AZOA_NODE_BASE.
export const AZOA_NODE_BASE_DEFAULT = "https://azoa-api-production.up.railway.app";
export const AZOA_SERVICE = "azoa-api";
export const RAILWAY_ENVIRONMENT = "3443bd75-e5e6-4bf9-9795-a7f2ae809b14";

export async function checkGuard(fetchImpl = fetch) {
  let body;
  try {
    const res = await fetchImpl(BASE + "/api/health", { signal: AbortSignal.timeout(20_000) });
    body = await res.json();
  } catch (e) {
    return { ok: false, reason: `health unreadable (${String(e.message || e).slice(0, 60)})` };
  }
  if (body?.[GUARD_FIELD] !== GUARD_VALUE) {
    return {
      ok: false,
      reason: `${GUARD_FIELD}=${JSON.stringify(body?.[GUARD_FIELD] ?? null)} (expected the QA marker; is the post-azoa-sdk client deployed?)`,
    };
  }
  return { ok: true, body };
}
