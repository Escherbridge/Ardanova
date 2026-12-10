// G2-G5 orchestration. Dependencies are injected so the guards are testable without a node.
// Output lines are status words only; never a password, token, link code or credential.
import crypto from "node:crypto";
import {
  ATTEST_REASON,
  Refusal,
  assertMayAttest,
  assertQaHandle,
  attestationExpiry,
  azoaStepsFor,
  qaEmailFor,
} from "./guards.mjs";
import { parseHandoffDelivery } from "./azoa-node.mjs";

const generatePassword = () =>
  crypto.randomBytes(24).toString("base64url") + "-Aa1";

/** G2: open registration; idempotent through the local store (the node never names who holds an email). */
export async function registerMember({ handle, node, store, saveEntry, log }) {
  assertQaHandle(handle);
  if (store[handle]?.userId) return log(`AZOA-REGISTERED ${handle} (already)`);
  const password = generatePassword();
  const created = await node.register({
    username: handle,
    email: qaEmailFor(handle),
    password,
  });
  if (!created?.id)
    throw new Refusal(`register for ${handle} returned no account id`);
  saveEntry(handle, {
    userId: created.id,
    email: qaEmailFor(handle),
    password,
  });
  log(`AZOA-REGISTERED ${handle}`);
}

/** G3: operator attestation, every guard before the first call. */
export async function attestMember({
  handle,
  node,
  store,
  posture,
  adapterGuardOk,
  operator,
  saveEntry,
  log,
  now = new Date(),
}) {
  const entry = store[handle];
  if (!entry?.userId)
    throw new Refusal(
      `no registered AZOA account for ${handle}; run azoa-register first`,
    );
  assertMayAttest({
    handle,
    avatarEmail: entry.email,
    posture,
    adapterGuardOk,
  });
  const { accessToken } = await node.operatorLogin(operator);
  const expiresAt = attestationExpiry(now);
  const existing = await node
    .readAttestation(accessToken, entry.userId)
    .catch(() => null);
  if (existing?.honoured === true && new Date(existing.expiresAt) > now) {
    return log(`ATTESTED ${handle} until ${existing.expiresAt} (already)`);
  }
  const view = await node.attestKyc(accessToken, entry.userId, {
    reason: ATTEST_REASON,
    expiresAt: expiresAt.toISOString(),
  });
  saveEntry(handle, {
    attestedUntil: view?.expiresAt ?? expiresAt.toISOString(),
  });
  log(`ATTESTED ${handle} until ${view?.expiresAt ?? expiresAt.toISOString()}`);
}

/**
 * G4: the product's two-phase link. ArdaNova handoff (as the member) -> operator reads the
 * operator_stub delivery -> the member signs in on the node and approves -> node link code ->
 * ArdaNova link/confirm as the member. The code lives only in local variables.
 */
export async function linkMember({
  handle,
  node,
  trpc,
  sessionCookieValue,
  store,
  operator,
  saveEntry,
  log,
}) {
  assertQaHandle(handle);
  const entry = store[handle];
  if (!entry?.userId)
    throw new Refusal(`no registered AZOA account for ${handle}`);
  if (entry.linked === true) return log(`AZOA-LINKED ${handle} (already)`);

  const handoff = await trpc(
    "money.createHandoff",
    "mutation",
    { expectedSubject: handle },
    sessionCookieValue,
  );
  if (!handoff?.requestId)
    throw new Refusal(`ArdaNova handoff for ${handle} returned no request id`);
  const { accessToken: operatorToken } = await node.operatorLogin(operator);
  const parsed = parseHandoffDelivery(
    await node.readHandoffDelivery(operatorToken, handoff.requestId),
  );
  if (!parsed?.claimToken) {
    throw new Refusal(
      `handoff for ${handle} carries no claim token (ownership ${handoff.ownership ?? "unknown"}); link branch unavailable`,
    );
  }
  const { token } = await node.linkSignIn({
    requestId: parsed.requestId,
    claimToken: parsed.claimToken,
    email: entry.email,
    password: entry.password,
  });
  let approved = await node.linkApprove(
    token,
    parsed.requestId,
    parsed.claimToken,
  );
  let code = approved?.linkCode;
  approved = null;
  if (!code) throw new Refusal(`node issued no link code for ${handle}`);
  const outcome = await trpc(
    "money.confirmAzoaLink",
    "mutation",
    { code },
    sessionCookieValue,
  );
  code = null;
  if (outcome?.outcome !== "linked")
    throw new Refusal(
      `link refused for ${handle}: ${outcome?.reason ?? "unconfirmed"}`,
    );
  saveEntry(handle, { linked: true });
  log(`AZOA-LINKED ${handle}${outcome.alreadyLinked ? " (already)" : ""}`);
}

/**
 * Claim path (new-account flow): ArdaNova handoff as the member -> operator reads the operator_stub delivery ->
 * the account holder claims the provisioned child on the node (sets a password) and approves ArdaNova's access.
 * The claimed account is stored under `claim`; a separately registered account (if any) is untouched.
 */
export async function claimMember({
  handle,
  node,
  trpc,
  sessionCookieValue,
  store,
  operator,
  saveEntry,
  log,
}) {
  assertQaHandle(handle);
  if (store[handle]?.claim?.approved === true)
    return log(`AZOA-CLAIMED ${handle} (already)`);
  const status = await trpc(
    "money.accountStatus",
    "query",
    { expectedSubject: handle },
    sessionCookieValue,
  ).catch(() => null);
  if (status?.ownership === "claimed" && status?.kycReady === true) {
    saveEntry(handle, {
      claim: { approved: true, serverVerified: true },
    });
    return log(`AZOA-CLAIMED ${handle} (already)`);
  }
  const handoff = await trpc(
    "money.createHandoff",
    "mutation",
    { expectedSubject: handle },
    sessionCookieValue,
  );
  if (!handoff?.requestId)
    throw new Refusal(`ArdaNova handoff for ${handle} returned no request id`);
  const { accessToken: operatorToken } = await node.operatorLogin(operator);
  const parsed = parseHandoffDelivery(
    await node.readHandoffDelivery(operatorToken, handoff.requestId),
  );
  if (!parsed?.claimToken || !parsed.targetUserId) {
    throw new Refusal(
      `handoff for ${handle} carries no claim token or target (ownership ${handoff.ownership ?? "unknown"})`,
    );
  }
  const password = generatePassword();
  let claimed = await node.claim({
    targetUserId: parsed.targetUserId,
    claimToken: parsed.claimToken,
    newPassword: password,
  });
  const bearer = claimed?.token ?? claimed?.Token;
  claimed = null;
  if (!bearer)
    throw new Refusal(
      `node issued no session for the claimed account of ${handle}`,
    );
  const claim = {
    userId: parsed.targetUserId,
    email: qaEmailFor(handle),
    password,
  };
  saveEntry(handle, { claim: { ...claim, approved: false } });
  await node.handoffApprove(bearer, parsed.requestId);
  saveEntry(handle, { claim: { ...claim, approved: true } });
  log(`AZOA-CLAIMED ${handle}`);
}

/** Operator attestation of the CLAIMED account: same guards as G3, subject = the claimed child (the email is the handle's own qa address the handoff was delivered to). */
export async function attestClaimed({
  handle,
  store,
  saveEntry,
  log,
  ...rest
}) {
  const claim = store[handle]?.claim;
  if (!claim?.userId) {
    if (claim?.approved === true && claim?.serverVerified === true) {
      return log(`ATTESTED ${handle} (already)`);
    }
    throw new Refusal(
      `no claimed AZOA account for ${handle}; run azoa-claim first`,
    );
  }
  return attestMember({
    handle,
    store: { [handle]: { userId: claim.userId, email: claim.email } },
    saveEntry: (_handle, patch) =>
      saveEntry(handle, { claim: { ...claim, ...patch } }),
    log,
    ...rest,
  });
}

/** G5: per persona in order; skips honestly while the Phase B gate is closed. Prints counts. */
export async function seedAzoa({ personas, posture, run, log, mode = "link" }) {
  if (!posture?.ok || !posture.gateOpen) {
    log(
      `SKIPPED node not Live testnet (${posture?.ok ? `mode=${posture.mode} network=${posture.network}` : (posture?.reason ?? "posture unreadable")})`,
    );
    return { skipped: true };
  }
  const counts =
    mode === "claim"
      ? { claim: 0, "attest-claimed": 0 }
      : { register: 0, attest: 0, link: 0 };
  const failures = [];
  for (const persona of personas) {
    for (const step of azoaStepsFor(persona, mode)) {
      try {
        await run(step, persona.handle);
        counts[step] += 1;
      } catch (err) {
        failures.push({
          handle: persona.handle,
          step,
          message: err?.message ?? String(err),
        });
        log(
          `ERROR ${persona.handle} (${step}): ${err?.message ?? String(err)}`,
        );
        break;
      }
    }
  }
  if (mode === "claim") {
    log(`AZOA-CLAIMED ${counts.claim}`);
    log(`AZOA-ATTESTED ${counts["attest-claimed"]}`);
  } else {
    log(`AZOA-REGISTERED ${counts.register}`);
    log(`AZOA-ATTESTED ${counts.attest}`);
    log(`AZOA-LINKED ${counts.link}`);
  }
  if (failures.length > 0) {
    throw new Error(
      `seedAzoa had ${failures.length} failure(s): ${failures.map((f) => `${f.handle}:${f.step}`).join(", ")}`,
    );
  }
  return { skipped: false, counts };
}
