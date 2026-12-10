import assert from "node:assert/strict";
import { test } from "node:test";
import {
  attestClaimed,
  attestMember,
  claimMember,
  linkMember,
  registerMember,
  seedAzoa,
} from "../azoa-flow.mjs";
import { parseHandoffDelivery } from "../azoa-node.mjs";
import { assertRowsRequest, buildRowsScript } from "../rows-queries.mjs";
import {
  ATTEST_REASON,
  Refusal,
  attestationExpiry,
  azoaStepsFor,
  evaluateNodePosture,
  resolveSeedRole,
} from "../guards.mjs";

const testnetLive = evaluateNodePosture({
  result: { defaultNetwork: "testnet", blockchainMode: "live" },
});
const devnetSimulated = evaluateNodePosture({
  result: { defaultNetwork: "devnet", blockchainMode: "simulated" },
});

/** Node double that records every call so a refusal can be proven to happen before any request. */
function recordingNode() {
  const calls = [];
  const record =
    (name, value) =>
    async (...args) => (
      calls.push(name),
      typeof value === "function" ? value(...args) : value
    );
  return {
    calls,
    register: record("register", {
      id: "11111111-1111-4111-8111-111111111111",
    }),
    operatorLogin: record("operatorLogin", { accessToken: "opaque" }),
    readAttestation: record("readAttestation", null),
    attestKyc: record("attestKyc", (_t, _u, body) => ({
      expiresAt: body.expiresAt,
    })),
  };
}
const quietLog = () => {};

test("posture: mainnet or unreadable node is refused; gate opens only for live + testnet", () => {
  assert.equal(
    evaluateNodePosture({
      result: { defaultNetwork: "mainnet", blockchainMode: "live" },
    }).ok,
    false,
  );
  assert.equal(evaluateNodePosture(null).ok, false);
  assert.equal(
    evaluateNodePosture({
      result: { defaultNetwork: "testnet", blockchainMode: "weird" },
    }).ok,
    false,
  );
  assert.deepEqual(
    [devnetSimulated.ok, devnetSimulated.gateOpen],
    [true, false],
  );
  assert.deepEqual([testnetLive.ok, testnetLive.gateOpen], [true, true]);
});

test("attest refuses a non-qa subject, mainnet, a foreign email and a failed adapter guard before any node call", async () => {
  const base = {
    posture: testnetLive,
    adapterGuardOk: true,
    operator: { username: "u", password: "p" },
    saveEntry() {},
    log() {},
  };
  const qaStore = {
    "qa-amara": { userId: "u1", email: "qa-amara@qa.ardanova.test" },
  };
  const mainnet = evaluateNodePosture({
    result: { defaultNetwork: "mainnet", blockchainMode: "live" },
  });
  const cases = [
    [
      "real-person",
      {
        "real-person": { userId: "u1", email: "real-person@qa.ardanova.test" },
      },
      base,
    ],
    [
      "qa-amara",
      { "qa-amara": { userId: "u1", email: "amara@gmail.com" } },
      base,
    ],
    ["qa-amara", qaStore, { ...base, posture: mainnet }],
    ["qa-amara", qaStore, { ...base, adapterGuardOk: false }],
  ];
  for (const [handle, store, deps] of cases) {
    const node = recordingNode();
    await assert.rejects(
      attestMember({ handle, node, store, ...deps }),
      Refusal,
    );
    assert.deepEqual(node.calls, [], `no node call for ${handle}`);
  }
});

test("attest sends the fixed reason and an expiry of at most 30 days", async () => {
  const node = recordingNode();
  let sent;
  node.attestKyc = async (_t, _u, body) => (
    (sent = body),
    { expiresAt: body.expiresAt }
  );
  const now = new Date("2026-12-02T00:00:00Z");
  await attestMember({
    handle: "qa-amara",
    node,
    now,
    posture: devnetSimulated,
    adapterGuardOk: true,
    operator: { username: "u", password: "p" },
    store: { "qa-amara": { userId: "u1", email: "qa-amara@qa.ardanova.test" } },
    saveEntry() {},
    log() {},
  });
  assert.equal(sent.reason, ATTEST_REASON);
  assert.equal(sent.expiresAt, "2027-01-01T00:00:00.000Z");
  assert.equal(
    attestationExpiry(now, 365).toISOString(),
    "2027-01-01T00:00:00.000Z",
  );
});

test("register is idempotent through the store and refuses non-qa handles", async () => {
  const node = recordingNode();
  const saved = {};
  const saveEntry = (h, patch) => (saved[h] = { ...saved[h], ...patch });
  await registerMember({
    handle: "qa-amara",
    node,
    store: {},
    saveEntry,
    log: quietLog,
  });
  assert.equal(saved["qa-amara"].email, "qa-amara@qa.ardanova.test");
  await registerMember({
    handle: "qa-amara",
    node,
    store: saved,
    saveEntry,
    log: quietLog,
  });
  assert.equal(node.calls.filter((c) => c === "register").length, 1);
  await assert.rejects(
    registerMember({
      handle: "bob",
      node,
      store: {},
      saveEntry,
      log: quietLog,
    }),
    Refusal,
  );
});

test("seed --azoa skips honestly while the node is not live testnet, and runs steps in order once open", async () => {
  const lines = [];
  const personas = [
    {
      handle: "qa-a",
      seed: { azoa: { register: true, attest: true, link: true } },
    },
    { handle: "qa-b", seed: {} },
  ];
  const skipped = await seedAzoa({
    personas,
    posture: devnetSimulated,
    run: () => assert.fail("must not run"),
    log: (l) => lines.push(l),
  });
  assert.equal(skipped.skipped, true);
  assert.match(lines[0], /^SKIPPED node not Live testnet/);

  const order = [];
  const ran = await seedAzoa({
    personas,
    posture: testnetLive,
    run: async (s, h) => order.push(`${s}:${h}`),
    log: (l) => lines.push(l),
  });
  assert.deepEqual(order, ["register:qa-a", "attest:qa-a", "link:qa-a"]);
  assert.deepEqual(ran.counts, { register: 1, attest: 1, link: 1 });
});

test("link stops without a claim token instead of improvising", async () => {
  const node = {
    ...recordingNode(),
    readHandoffDelivery: async () => ({
      text: "Review.\nhttps://h/consent#requestId=r1&targetUserId=t1",
    }),
  };
  const trpc = async () => ({ requestId: "r1", ownership: "claimed" });
  await assert.rejects(
    linkMember({
      handle: "qa-amara",
      node,
      trpc,
      sessionCookieValue: "x",
      operator: { username: "u", password: "p" },
      saveEntry() {},
      log() {},
      store: {
        "qa-amara": {
          userId: "u1",
          email: "qa-amara@qa.ardanova.test",
          password: "pw",
        },
      },
    }),
    /no claim token/,
  );
});

test("delivery text parser pulls requestId and token from the link fragment", () => {
  const parsed = parseHandoffDelivery({
    text: "Review your account.\nhttps://hosted/claim#requestId=abc&targetUserId=def&token=tok%2B1",
  });
  assert.deepEqual(parsed, {
    requestId: "abc",
    claimToken: "tok+1",
    targetUserId: "def",
  });
  assert.equal(parseHandoffDelivery({ text: "no link" }), null);
});

test("seed role: allow-list, ADMIN only for qa-operator-* handles", () => {
  assert.equal(resolveSeedRole({ handle: "qa-x" }), "INDIVIDUAL");
  assert.equal(
    resolveSeedRole({ handle: "qa-operator-sven", seed: { role: "ADMIN" } }),
    "ADMIN",
  );
  assert.throws(
    () => resolveSeedRole({ handle: "qa-x", seed: { role: "ADMIN" } }),
    Refusal,
  );
  assert.throws(
    () =>
      resolveSeedRole({
        handle: "qa-operator-sven",
        seed: { role: "SUPERUSER" },
      }),
    Refusal,
  );
});

test("rows: unknown query or non-qa handle refused; script is a single findMany over fixed columns", () => {
  assert.throws(() => assertRowsRequest("users", "qa-x"));
  assert.throws(() => assertRowsRequest("funding", "demo-sponsor"));
  const script = buildRowsScript("user-link", "qa-newbie-amara");
  assert.match(script, /findMany/);
  assert.doesNotMatch(
    script,
    /email|\$executeRaw|\.(create|update|delete|upsert)\(/,
  );
});

test("link: createHandoff carries expectedSubject (the product's subjectProcedure rejects a bare mutation with 400)", async () => {
  const seen = [];
  const node = {
    ...recordingNode(),
    readHandoffDelivery: async () => ({
      text: "x\nhttps://h/c#requestId=r1&targetUserId=t1",
    }),
  };
  const trpc = async (procedure, _kind, input) => (
    seen.push([procedure, input]),
    { requestId: "r1", ownership: "claimed" }
  );
  await assert.rejects(
    linkMember({
      handle: "qa-amara",
      node,
      trpc,
      sessionCookieValue: "x",
      operator: { username: "u", password: "p" },
      saveEntry() {},
      log() {},
      store: {
        "qa-amara": {
          userId: "u1",
          email: "qa-amara@qa.ardanova.test",
          password: "pw",
        },
      },
    }),
    /no claim token/,
  );
  assert.deepEqual(seen[0], [
    "money.createHandoff",
    { expectedSubject: "qa-amara" },
  ]);
});

test("link: createHandoff carries expectedSubject (the product's subjectProcedure rejects a bare mutation with 400)", async () => {
  const seen = [];
  const node = {
    ...recordingNode(),
    readHandoffDelivery: async () => ({
      text: "x\nhttps://h/c#requestId=r1&targetUserId=t1",
    }),
  };
  const trpc = async (procedure, _kind, input) => (
    seen.push([procedure, input]),
    { requestId: "r1", ownership: "claimed" }
  );
  await assert.rejects(
    linkMember({
      handle: "qa-amara",
      node,
      trpc,
      sessionCookieValue: "x",
      operator: { username: "u", password: "p" },
      saveEntry() {},
      log() {},
      store: {
        "qa-amara": {
          userId: "u1",
          email: "qa-amara@qa.ardanova.test",
          password: "pw",
        },
      },
    }),
    /no claim token/,
  );
  assert.deepEqual(seen[0], [
    "money.createHandoff",
    { expectedSubject: "qa-amara" },
  ]);
});

test("claim mode: persona steps, claim flow order, no register/link, token never logged", async () => {
  assert.deepEqual(
    azoaStepsFor(
      { seed: { azoa: { register: true, attest: true, link: true } } },
      "claim",
    ),
    ["claim", "attest-claimed"],
  );
  assert.deepEqual(
    azoaStepsFor({ seed: { azoa: { link: false } } }, "claim"),
    [],
  );

  const calls = [];
  const lines = [];
  const node = {
    operatorLogin: async () => ({ accessToken: "op" }),
    readHandoffDelivery: async () => ({
      text: "x\nhttps://h/c#requestId=r1&targetUserId=t1&token=secret-claim",
    }),
    claim: async (b) => (
      calls.push(["claim", b.targetUserId, b.claimToken]),
      { token: "member-bearer" }
    ),
    handoffApprove: async (bearer, id) => calls.push(["approve", bearer, id]),
  };
  const saved = [];
  const trpc = async (p, _k, input) => {
    calls.push([p, input]);
    if (p === "money.accountStatus")
      return { ownership: "none", kycReady: false };
    return { requestId: "r1", ownership: "custodial" };
  };
  await claimMember({
    handle: "qa-amara",
    node,
    trpc,
    sessionCookieValue: "c",
    operator: {},
    store: {},
    saveEntry: (h, p) => saved.push([h, p]),
    log: (l) => lines.push(l),
  });
  assert.deepEqual(calls, [
    ["money.accountStatus", { expectedSubject: "qa-amara" }],
    ["money.createHandoff", { expectedSubject: "qa-amara" }],
    ["claim", "t1", "secret-claim"],
    ["approve", "member-bearer", "r1"],
  ]);
  assert.deepEqual(saved.at(-1)[1].claim.approved, true);
  assert.equal(saved.at(-1)[1].claim.userId, "t1");
  assert.deepEqual(lines, ["AZOA-CLAIMED qa-amara"]);
  assert.doesNotMatch(JSON.stringify(lines), /secret-claim|member-bearer/);
  await assert.rejects(
    claimMember({
      handle: "real-person",
      node,
      trpc,
      sessionCookieValue: "c",
      operator: {},
      store: {},
      saveEntry() {},
      log() {},
    }),
    Refusal,
  );
});

test("claim mode: attesting the claimed child keeps every G3 guard and targets the child id", async () => {
  const rec = recordingNode();
  const saved = [];
  await attestClaimed({
    handle: "qa-amara",
    node: rec,
    store: {
      "qa-amara": {
        claim: {
          userId: "child-1",
          email: "qa-amara@qa.ardanova.test",
          approved: true,
        },
      },
    },
    posture: testnetLive,
    adapterGuardOk: true,
    operator: {},
    saveEntry: (h, p) => saved.push(p),
    log() {},
  });
  assert.ok(rec.calls.includes("attestKyc"));
  await assert.rejects(
    attestClaimed({
      handle: "qa-amara",
      node: rec,
      store: {},
      posture: testnetLive,
      adapterGuardOk: true,
      operator: {},
      saveEntry() {},
      log() {},
    }),
    /no claimed/,
  );
  await assert.rejects(
    attestClaimed({
      handle: "qa-amara",
      node: rec,
      store: {
        "qa-amara": {
          claim: { userId: "child-1", email: "qa-amara@qa.ardanova.test" },
        },
      },
      posture: evaluateNodePosture({
        result: { defaultNetwork: "mainnet", blockchainMode: "live" },
      }),
      adapterGuardOk: true,
      operator: {},
      saveEntry() {},
      log() {},
    }),
    Refusal,
  );
});

test("claim mode: skips already-claimed server-verified persona without createHandoff and seedAzoa continues past per-persona failures", async () => {
  const calls = [];
  const lines = [];
  const store = {};
  await claimMember({
    handle: "qa-tomas",
    node: {},
    trpc: async (p, _k, input) => {
      calls.push([p, input]);
      return { ownership: "claimed", kycReady: true };
    },
    sessionCookieValue: "c",
    operator: {},
    store,
    saveEntry: (h, patch) => {
      store[h] = { ...(store[h] ?? {}), ...patch };
    },
    log: (l) => lines.push(l),
  });
  assert.deepEqual(calls, [
    ["money.accountStatus", { expectedSubject: "qa-tomas" }],
  ]);
  assert.deepEqual(lines, ["AZOA-CLAIMED qa-tomas (already)"]);

  await attestClaimed({
    handle: "qa-tomas",
    node: {},
    store,
    posture: testnetLive,
    adapterGuardOk: true,
    operator: {},
    saveEntry() {},
    log: (l) => lines.push(l),
  });
  assert.deepEqual(lines, [
    "AZOA-CLAIMED qa-tomas (already)",
    "ATTESTED qa-tomas (already)",
  ]);

  const visited = [];
  const batchLogs = [];
  await assert.rejects(
    seedAzoa({
      personas: [
        { handle: "qa-first", seed: { azoa: { link: true, attest: true } } },
        { handle: "qa-second", seed: { azoa: { link: true, attest: true } } },
      ],
      posture: testnetLive,
      mode: "claim",
      run: async (step, handle) => {
        visited.push([handle, step]);
        if (handle === "qa-first") throw new Error("boom");
      },
      log: (l) => batchLogs.push(l),
    }),
    /1 failure\(s\): qa-first:claim/,
  );
  assert.deepEqual(visited, [
    ["qa-first", "claim"],
    ["qa-second", "claim"],
    ["qa-second", "attest-claimed"],
  ]);
  assert.ok(batchLogs.some((l) => l.includes("ERROR qa-first (claim): boom")));
});
