// Thin HTTP client for the AZOA node doors the adapter uses; fetch is injectable for tests.
// Errors carry status + code only, never a response body, so a credential echoed back cannot reach a log.

export class NodeError extends Error {
  constructor(step, status, code) {
    super(`${step} failed (status ${status}${code ? `, code ${code}` : ""})`);
    this.step = step;
    this.status = status;
    this.code = code ?? null;
  }
}

export function createNodeClient({
  baseUrl,
  fetchImpl = fetch,
  timeoutMs = 30_000,
}) {
  const root = baseUrl.replace(/\/$/, "");

  async function call(step, method, route, { body, bearer } = {}) {
    const res = await fetchImpl(root + route, {
      method,
      headers: {
        "content-type": "application/json",
        ...(bearer ? { authorization: `Bearer ${bearer}` } : {}),
      },
      body: body === undefined ? undefined : JSON.stringify(body),
      signal: AbortSignal.timeout(timeoutMs),
    });
    let parsed = null;
    try {
      parsed = await res.json();
    } catch {
      /* non-JSON body */
    }
    if (!res.ok || parsed?.isError) {
      throw new NodeError(
        step,
        res.status,
        typeof parsed?.code === "string" ? parsed.code : null,
      );
    }
    return parsed?.result ?? parsed;
  }

  return {
    register: ({ username, email, password }) =>
      call("register", "POST", "/api/user/register", {
        body: { username, email, password },
      }),
    operatorLogin: ({ username, password }) =>
      call("operator-login", "POST", "/api/operator/session", {
        body: { username, password },
      }),
    attestKyc: (bearer, userId, { reason, expiresAt }) =>
      call("attest", "POST", `/api/operator/users/${userId}/kyc-attestation`, {
        bearer,
        body: { reason, expiresAt },
      }),
    readAttestation: (bearer, userId) =>
      call(
        "attest-read",
        "GET",
        `/api/operator/users/${userId}/kyc-attestation`,
        { bearer },
      ),
    readHandoffDelivery: (bearer, requestId) =>
      call(
        "handoff-delivery",
        "GET",
        `/api/operator/member-handoff-deliveries/${requestId}`,
        { bearer },
      ),
    // Claim path: the account holder sets a password for the provisioned child (anonymous; the claim token proves the handoff).
    claim: ({ targetUserId, claimToken, newPassword }) =>
      call("claim", "POST", "/api/user/claim", {
        body: { targetUserId, claimToken, newPassword },
      }),
    handoffApprove: (bearer, requestId) =>
      call(
        "handoff-approve",
        "POST",
        `/api/user/handoffs/${requestId}/approve`,
        { bearer, body: {} },
      ),
    linkSignIn: ({ requestId, claimToken, email, password }) =>
      call("link-sign-in", "POST", "/api/user/handoffs/link/sign-in", {
        body: { requestId, claimToken, email, password },
      }),
    linkApprove: (bearer, requestId, claimToken) =>
      call(
        "link-approve",
        "POST",
        `/api/user/handoffs/${requestId}/link/approve`,
        {
          bearer,
          body: { claimToken },
        },
      ),
  };
}

/** Public posture read: GET /api/network -> { result: { defaultNetwork, blockchainMode } }. */
export async function readNetwork(baseUrl, fetchImpl = fetch) {
  const res = await fetchImpl(baseUrl.replace(/\/$/, "") + "/api/network", {
    signal: AbortSignal.timeout(30_000),
  });
  return res.json();
}

/**
 * Pulls requestId + claim token out of the operator_stub delivery text (the link ends
 * `...#requestId=<guid>&targetUserId=<guid>[&token=<opaque>]`). A claimed-ownership
 * handoff carries no token, which is a refusal: the link branch cannot start without one.
 */
export function parseHandoffDelivery(delivery) {
  const text = String(delivery?.text ?? delivery?.Text ?? "");
  const match = text.match(/#([^\s]+)/);
  if (!match) return null;
  const params = new URLSearchParams(match[1]);
  const requestId = params.get("requestId");
  const token = params.get("token");
  if (!requestId) return null;
  return {
    requestId,
    claimToken: token,
    targetUserId: params.get("targetUserId"),
  };
}
