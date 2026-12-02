import assert from "node:assert/strict";
import { test } from "node:test";
import {
  balanceFromAccount, classifyTxid, createIndexer, judgeAccountFunded, judgeAssetOptedIn, judgeAssetTransfer,
  judgeBalanceDelta, judgeOptInTx, judgePayment, judgeTxConfirmed, runCheck,
} from "../../checks/chain.mjs";

const TXID = "A".repeat(52);
const MEMBER = "MEMBERADDRESS";
const axfer = (over = {}, transfer = {}) => ({
  "current-round": 100,
  transaction: {
    "confirmed-round": 99, "tx-type": "axfer", sender: "TREASURY",
    "asset-transfer-transaction": { "asset-id": 7, amount: 500, receiver: MEMBER, ...transfer }, ...over,
  },
});

test("txid format: real base32 passes, sim: prefix hard-fails, junk is malformed", () => {
  assert.deepEqual([classifyTxid(TXID), classifyTxid("sim:abc123"), classifyTxid("abc")], ["real", "simulated", "malformed"]);
  const verdict = judgeTxConfirmed(axfer(), { txid: "sim:0001" });
  assert.deepEqual([verdict.ok, verdict.hard], [false, true]);
});

test("confirmed round must be > 0 and tx-type must match", () => {
  assert.equal(judgeTxConfirmed(axfer(), { txid: TXID, expectType: "axfer" }).ok, true);
  assert.equal(judgeTxConfirmed(axfer({ "confirmed-round": 0 }), { txid: TXID }).ok, false);
  assert.equal(judgeTxConfirmed(null, { txid: TXID }).ok, false);
  assert.equal(judgeTxConfirmed(axfer(), { txid: TXID, expectType: "pay" }).hard, true);
});

test("asset transfer compares asset id, base-unit amount, sender and receiver exactly", () => {
  const expectation = { txid: TXID, assetId: 7, amount: "500", sender: "TREASURY", receiver: MEMBER };
  assert.equal(judgeAssetTransfer(axfer(), expectation).ok, true);
  assert.match(judgeAssetTransfer(axfer({}, { amount: 501 }), expectation).detail, /amount/);
  assert.match(judgeAssetTransfer(axfer({ sender: "OTHER" }), expectation).detail, /sender/);
});

test("opt-in tx is axfer amount 0 with sender == receiver", () => {
  assert.equal(judgeOptInTx(axfer({ sender: MEMBER }, { amount: 0 }), TXID).ok, true);
  assert.equal(judgeOptInTx(axfer({ sender: "TREASURY" }, { amount: 0 }), TXID).ok, false);
});

test("payment, account funding and opt-in holdings parse indexer fixtures", () => {
  const pay = { transaction: { "confirmed-round": 5, "tx-type": "pay", "payment-transaction": { receiver: MEMBER, amount: 200000 } } };
  assert.equal(judgePayment(pay, { txid: TXID, receiver: MEMBER, amount: 200000 }).ok, true);
  assert.equal(judgePayment(pay, { txid: TXID, receiver: MEMBER, amount: 1 }).ok, false);

  const funded = { account: { amount: 300000, "min-balance": 200000, status: "Offline", "created-at-round": 12 } };
  assert.equal(judgeAccountFunded(funded).ok, true);
  assert.equal(judgeAccountFunded({ account: { ...funded.account, amount: 100000 } }).ok, false);

  assert.equal(judgeAssetOptedIn({ assets: [{ "asset-id": 7, amount: 0, deleted: false }] }, 7).ok, true);
  assert.equal(judgeAssetOptedIn({ assets: [{ "asset-id": 7, amount: 0, deleted: true }] }, 7).ok, false);
  assert.equal(judgeAssetOptedIn({ assets: [] }, 7).ok, false);
});

test("balance delta is exact and reads native vs asset balances", () => {
  const account = { account: { amount: 900, assets: [{ "asset-id": 7, amount: 1500 }] } };
  assert.deepEqual([balanceFromAccount(account), balanceFromAccount(account, 7), balanceFromAccount(account, 8)], [900n, 1500n, 0n]);
  assert.equal(judgeBalanceDelta({ before: 1000, after: 1500, expectedDelta: 500 }).ok, true);
  assert.equal(judgeBalanceDelta({ before: 1000, after: 1499, expectedDelta: 500 }).ok, false);
});

test("an unreachable indexer fails closed as INFRA after polling, a 404 keeps polling until it appears", async () => {
  const sleeps = [];
  const sleep = async (ms) => sleeps.push(ms);
  const down = createIndexer({ fetchImpl: async () => { throw new Error("ECONNREFUSED"); }, sleep, timeoutMs: 6000, intervalMs: 3000 });
  const verdict = await runCheck(down, { kind: "txConfirmed", txid: TXID });
  assert.deepEqual([verdict.ok, verdict.infra], [false, true]);
  assert.equal(sleeps.length, 2);

  let attempts = 0;
  const eventual = createIndexer({
    sleep,
    fetchImpl: async () => (++attempts < 3 ? { status: 404, ok: false } : { status: 200, ok: true, json: async () => axfer() }),
  });
  assert.equal((await runCheck(eventual, { kind: "txConfirmed", txid: TXID })).ok, true);
  assert.equal(attempts, 3);
});

test("a simulated txid ends polling immediately without a retry loop", async () => {
  let fetched = 0;
  const indexer = createIndexer({ fetchImpl: async () => (fetched++, { status: 404, ok: false }), sleep: async () => {} });
  const verdict = await runCheck(indexer, { kind: "txConfirmed", txid: "sim:deadbeef" });
  assert.equal(verdict.hard, true);
  assert.equal(fetched, 1);
});
