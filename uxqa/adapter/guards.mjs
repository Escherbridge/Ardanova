// Pure refusal rules for the AZOA adapter commands (no I/O); see uxqa/adapter/AGENTS.md.

export const QA_HANDLE_RULE = /^qa-[a-z0-9-]+$/;
export const QA_OPERATOR_HANDLE_RULE = /^qa-operator-[a-z0-9-]+$/;
export const QA_EMAIL_DOMAIN = "qa.ardanova.test";
export const ATTEST_REASON = "uxqa pass-02 test member";
export const ATTEST_MAX_DAYS = 30;
export const SEED_ROLE_ALLOW_LIST = ["INDIVIDUAL", "ADMIN"];
const NON_MAINNET_NETWORKS = new Set(["devnet", "testnet"]);

export class Refusal extends Error {}

export function qaEmailFor(handle) {
  assertQaHandle(handle);
  return `${handle}@${QA_EMAIL_DOMAIN}`;
}

export function assertQaHandle(handle) {
  if (typeof handle !== "string" || !QA_HANDLE_RULE.test(handle)) {
    throw new Refusal(
      `subject is not a qa-* handle: ${JSON.stringify(handle)}`,
    );
  }
}

export function assertQaEmail(email) {
  if (typeof email !== "string" || !email.endsWith(`@${QA_EMAIL_DOMAIN}`)) {
    throw new Refusal("avatar email is not @qa.ardanova.test");
  }
  assertQaHandle(email.slice(0, -(QA_EMAIL_DOMAIN.length + 1)));
}

/** G1: role allow-list; ADMIN only for qa-operator-* handles. */
export function resolveSeedRole(persona) {
  const role = persona?.seed?.role ?? "INDIVIDUAL";
  if (!SEED_ROLE_ALLOW_LIST.includes(role))
    throw new Refusal(`seed.role ${JSON.stringify(role)} not allowed`);
  if (role === "ADMIN" && !QA_OPERATOR_HANDLE_RULE.test(persona.handle)) {
    throw new Refusal(
      `seed.role ADMIN is only for qa-operator-* handles, got ${persona.handle}`,
    );
  }
  return role;
}

/**
 * Reads the node's public GET /api/network body. Mainnet (or anything unreadable) is refused;
 * `gateOpen` is the Phase B gate: executing chain mode live on a testnet-class default network.
 */
export function evaluateNodePosture(networkBody) {
  const result = networkBody?.result;
  const network = String(result?.defaultNetwork ?? "").toLowerCase();
  const mode = String(result?.blockchainMode ?? "").toLowerCase();
  if (!NON_MAINNET_NETWORKS.has(network)) {
    return {
      ok: false,
      gateOpen: false,
      network,
      mode,
      reason: `node default network ${JSON.stringify(network)} is not devnet/testnet`,
    };
  }
  if (mode !== "simulated" && mode !== "live") {
    return {
      ok: false,
      gateOpen: false,
      network,
      mode,
      reason: `node blockchainMode ${JSON.stringify(mode)} unreadable`,
    };
  }
  return {
    ok: true,
    gateOpen: mode === "live" && network === "testnet",
    network,
    mode,
  };
}

/** Attestation expiry: now + days, capped at ATTEST_MAX_DAYS. */
export function attestationExpiry(now = new Date(), days = ATTEST_MAX_DAYS) {
  const capped = Math.min(Math.max(1, days), ATTEST_MAX_DAYS);
  return new Date(now.getTime() + capped * 24 * 60 * 60 * 1000);
}

/** All pre-call checks for one attestation; throws Refusal. */
export function assertMayAttest({
  handle,
  avatarEmail,
  posture,
  adapterGuardOk,
}) {
  assertQaHandle(handle);
  if (!adapterGuardOk) throw new Refusal("adapter guard not OK");
  if (!posture?.ok)
    throw new Refusal(posture?.reason ?? "node posture unreadable");
  assertQaEmail(avatarEmail);
  if (avatarEmail !== qaEmailFor(handle))
    throw new Refusal("avatar email does not belong to this handle");
}

/** Maps the persona seed.azoa flags to the ordered steps G5 runs. */
export function azoaStepsFor(persona, mode = "link") {
  const flags = persona?.seed?.azoa ?? {};
  // claim mode: the provisioned child is claimed and attested instead of registering/linking a separate account.
  if (mode === "claim")
    return flags.link === true ? ["claim", "attest-claimed"] : [];
  return ["register", "attest", "link"].filter((step) => flags[step] === true);
}
