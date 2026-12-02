// G7: public-indexer chain verifier for gold-tasks.json chainChecks.kinds (Algorand testnet).
// Pure GETs, 60s polling, fail-closed: an unreachable indexer is INFRA (ok:false, infra:true), never a pass.
// txids/addresses come from the run trace and the adapter `rows` command, never the agent's report.
// Run live checks: UXQA_CHAIN_CHECKS=<checks.json> node --test uxqa/checks/chain.mjs   (no env = no tests registered)
import fs from "node:fs";

export const INDEXER_BASE = "https://testnet-idx.algonode.cloud";
const TXID_PATTERN = /^[A-Z2-7]{52}$/;

/** "real" = 52-char base32; "simulated" = the node's `sim:` hash (hard FAIL on a live-testnet run). */
export function classifyTxid(txid) {
  const value = String(txid ?? "");
  if (/^sim:/i.test(value)) return "simulated";
  return TXID_PATTERN.test(value) ? "real" : "malformed";
}

const fail = (detail, extra = {}) => ({ ok: false, detail, ...extra });
const pass = (detail) => ({ ok: true, detail });

export function createIndexer({
  base = INDEXER_BASE,
  fetchImpl = fetch,
  sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
  timeoutMs = 60_000,
  intervalMs = 3_000,
} = {}) {
  /** One GET; 404 -> null (not found yet), network/5xx -> throws an infra error. */
  async function get(route) {
    let res;
    try {
      res = await fetchImpl(base + route, { signal: AbortSignal.timeout(20_000) });
    } catch (e) {
      throw Object.assign(new Error(`indexer unreachable (${String(e.message ?? e).slice(0, 60)})`), { infra: true });
    }
    if (res.status === 404) return null;
    if (!res.ok) throw Object.assign(new Error(`indexer status ${res.status}`), { infra: true });
    return res.json();
  }

  /** Polls `evaluate` until it passes, hard-fails, or the deadline; the last verdict is reported. */
  async function poll(evaluate) {
    let elapsed = 0;
    let last = fail("not evaluated");
    for (;;) {
      try {
        last = await evaluate();
      } catch (e) {
        if (!e.infra) throw e;
        last = fail(e.message, { infra: true });
      }
      if (last.ok || last.hard || elapsed >= timeoutMs) return last;
      await sleep(intervalMs);
      elapsed += intervalMs;
    }
  }

  return { get, poll };
}

/** Pure: transaction body -> verdict for txConfirmed (+ optional tx-type expectation). */
export function judgeTxConfirmed(body, { txid, expectType } = {}) {
  const kind = classifyTxid(txid);
  if (kind === "simulated") return fail(`simulated id on live testnet: ${String(txid).slice(0, 12)}...`, { hard: true });
  if (kind === "malformed") return fail("txid is not a 52-char base32 id", { hard: true });
  const tx = body?.transaction;
  if (!tx) return fail("transaction not found on indexer");
  if (!(tx["confirmed-round"] > 0)) return fail("transaction not confirmed (confirmed-round is 0)");
  if (expectType && tx["tx-type"] !== expectType) return fail(`tx-type ${tx["tx-type"]} != expected ${expectType}`, { hard: true });
  return pass(`confirmed in round ${tx["confirmed-round"]}`);
}

export function judgeAccountFunded(body) {
  const account = body?.account;
  if (!account) return fail("account not found on indexer");
  if (!(account.amount >= account["min-balance"])) return fail(`amount ${account.amount} < min-balance ${account["min-balance"]}`);
  if (!["Offline", "Online"].includes(account.status)) return fail(`status ${account.status}`);
  if (!(account["created-at-round"] > 0)) return fail("created-at-round is 0");
  return pass(`funded ${account.amount} >= min ${account["min-balance"]}`);
}

export function judgeAssetOptedIn(body, assetId) {
  const entry = (body?.assets ?? []).find((a) => Number(a["asset-id"]) === Number(assetId));
  if (!entry) return fail(`no opt-in entry for asset ${assetId}`);
  if (entry.deleted === true) return fail("asset holding is deleted");
  if (!(Number(entry.amount) >= 0)) return fail("holding amount unreadable");
  return pass(`opted in to ${assetId} (amount ${entry.amount})`);
}

/** Opt-in tx shape: axfer, amount 0, sender == receiver. */
export function judgeOptInTx(body, txid) {
  const confirmed = judgeTxConfirmed(body, { txid, expectType: "axfer" });
  if (!confirmed.ok) return confirmed;
  const tx = body.transaction;
  const transfer = tx["asset-transfer-transaction"] ?? {};
  if (Number(transfer.amount) !== 0 || tx.sender !== transfer.receiver) return fail("not an opt-in (amount 0, sender == receiver)", { hard: true });
  return confirmed;
}

export function judgeAssetTransfer(body, { txid, assetId, amount, sender, receiver }) {
  const confirmed = judgeTxConfirmed(body, { txid, expectType: "axfer" });
  if (!confirmed.ok) return confirmed;
  const tx = body.transaction;
  const transfer = tx["asset-transfer-transaction"] ?? {};
  const mismatches = [];
  if (assetId !== undefined && Number(transfer["asset-id"]) !== Number(assetId)) mismatches.push("asset-id");
  if (amount !== undefined && BigInt(transfer.amount ?? -1) !== BigInt(amount)) mismatches.push("amount");
  if (sender !== undefined && tx.sender !== sender) mismatches.push("sender");
  if (receiver !== undefined && transfer.receiver !== receiver) mismatches.push("receiver");
  return mismatches.length ? fail(`asset transfer mismatch: ${mismatches.join(", ")}`, { hard: true }) : confirmed;
}

export function judgePayment(body, { txid, receiver, amount }) {
  const confirmed = judgeTxConfirmed(body, { txid, expectType: "pay" });
  if (!confirmed.ok) return confirmed;
  const payment = body.transaction["payment-transaction"] ?? {};
  const mismatches = [];
  if (receiver !== undefined && payment.receiver !== receiver) mismatches.push("receiver");
  if (amount !== undefined && BigInt(payment.amount ?? -1) !== BigInt(amount)) mismatches.push("amount");
  return mismatches.length ? fail(`payment mismatch: ${mismatches.join(", ")}`, { hard: true }) : confirmed;
}

/** Pure: exact integer delta between two balance reads (fees are accounted by the caller's expectation). */
export function judgeBalanceDelta({ before, after, expectedDelta }) {
  const delta = BigInt(after) - BigInt(before);
  return delta === BigInt(expectedDelta) ? pass(`delta ${delta}`) : fail(`delta ${delta} != expected ${BigInt(expectedDelta)}`);
}

/** Asset (or native when assetId is null) balance from an /v2/accounts/{address} body. */
export function balanceFromAccount(body, assetId = null) {
  const account = body?.account;
  if (!account) return null;
  if (assetId === null || assetId === undefined) return BigInt(account.amount);
  const holding = (account.assets ?? []).find((a) => Number(a["asset-id"]) === Number(assetId));
  return holding ? BigInt(holding.amount) : 0n;
}

/** Live check runner: one check object in, verdict out. `hard` verdicts end polling immediately. */
export async function runCheck(indexer, check) {
  const fetchTx = (txid) => indexer.get(`/v2/transactions/${encodeURIComponent(txid)}`);
  const account = (address) => indexer.get(`/v2/accounts/${encodeURIComponent(address)}`);
  switch (check.kind) {
    case "txConfirmed":
      return indexer.poll(async () => judgeTxConfirmed(await fetchTx(check.txid), check));
    case "assetTransfer":
      return indexer.poll(async () => judgeAssetTransfer(await fetchTx(check.txid), check));
    case "payment":
      return indexer.poll(async () => judgePayment(await fetchTx(check.txid), check));
    case "accountFunded":
      return indexer.poll(async () => judgeAccountFunded(await account(check.address)));
    case "assetOptedIn":
      return indexer.poll(async () => {
        const holdings = await indexer.get(`/v2/accounts/${encodeURIComponent(check.address)}/assets?asset-id=${Number(check.assetId)}`);
        const holding = judgeAssetOptedIn(holdings, check.assetId);
        if (!holding.ok || !check.txid) return holding;
        return judgeOptInTx(await fetchTx(check.txid), check.txid);
      });
    case "balanceDelta":
      return indexer.poll(async () => {
        const now = balanceFromAccount(await account(check.address), check.assetId ?? null);
        if (now === null) return fail("account not found on indexer");
        return judgeBalanceDelta({ before: check.before, after: now, expectedDelta: check.expectedDelta });
      });
    default:
      return fail(`unknown chain check kind ${JSON.stringify(check.kind)}`, { hard: true });
  }
}

// node:test registration, only when a checks file is supplied.
if (process.env.UXQA_CHAIN_CHECKS) {
  const { test } = await import("node:test");
  const assert = (await import("node:assert/strict")).default;
  const checks = JSON.parse(fs.readFileSync(process.env.UXQA_CHAIN_CHECKS, "utf8"));
  const indexer = createIndexer();
  for (const check of checks) {
    test(`chain ${check.kind} ${check.label ?? ""}`.trim(), async () => {
      const verdict = await runCheck(indexer, check);
      assert.equal(verdict.ok, true, `${verdict.infra ? "INFRA: " : ""}${verdict.detail}`);
    });
  }
}
