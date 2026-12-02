// Entry for the AZOA commands: register | attest | link | seed-azoa. Spawned by adapter.mjs, and for
// operator-credentialed commands under `railway run --service azoa-api`, so NodeOperator__Username /
// NodeOperator__Password arrive as process.env only (never argv, stdout, disk).
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { createNodeClient, readNetwork } from "./azoa-node.mjs";
import {
  attestClaimed,
  attestMember,
  claimMember,
  linkMember,
  registerMember,
  seedAzoa,
} from "./azoa-flow.mjs";
import { readStore, updateEntry } from "./azoa-store.mjs";
import { createTrpcCaller } from "./ardanova-trpc.mjs";
import { Refusal, assertQaHandle, evaluateNodePosture } from "./guards.mjs";
import {
  AZOA_NODE_BASE_DEFAULT,
  BASE,
  SESSION_COOKIE_NAME,
  checkGuard,
} from "./target.mjs";

const repoRoot = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "..",
  "..",
);
const azoaStorePath =
  process.env.UXQA_AZOA_STORE ||
  path.join(repoRoot, "uxqa", ".secrets", "azoa.json");
const sessionsPath =
  process.env.UXQA_SESSIONS ||
  path.join(repoRoot, "uxqa", ".secrets", "sessions.json");
const log = (line) => console.log(line);

function operatorFromEnv() {
  const username = process.env["NodeOperator__Username"];
  const password = process.env["NodeOperator__Password"];
  if (!username || !password)
    throw new Refusal(
      "operator credential not in env (run via railway run --service azoa-api)",
    );
  return { username, password };
}

function sessionCookieFor(handle) {
  const sessions = JSON.parse(fs.readFileSync(sessionsPath, "utf8"));
  const value = sessions.find((s) => s.handle === handle)?.cookies?.[0]?.value;
  if (!value)
    throw new Refusal(`no minted session for ${handle}; run seed first`);
  return value;
}

async function main() {
  const [cmd, ...rest] = process.argv.slice(2);
  const guard = await checkGuard();
  if (!guard.ok) throw new Refusal(`adapter guard: ${guard.reason}`);

  const nodeBase = (
    process.env.AZOA_NODE_BASE || AZOA_NODE_BASE_DEFAULT
  ).replace(/\/$/, "");
  const node = createNodeClient({ baseUrl: nodeBase });
  const posture = evaluateNodePosture(
    await readNetwork(nodeBase).catch(() => null),
  );
  const trpc = createTrpcCaller({
    baseUrl: BASE,
    cookieName: SESSION_COOKIE_NAME,
  });
  const saveEntry = (handle, patch) =>
    updateEntry(azoaStorePath, handle, patch);
  const common = () => ({
    node,
    store: readStore(azoaStorePath),
    saveEntry,
    log,
  });

  const perHandle = {
    register: (handle) => registerMember({ handle, ...common() }),
    attest: (handle) =>
      attestMember({
        handle,
        ...common(),
        posture,
        adapterGuardOk: guard.ok,
        operator: operatorFromEnv(),
      }),
    link: (handle) =>
      linkMember({
        handle,
        ...common(),
        trpc,
        sessionCookieValue: sessionCookieFor(handle),
        operator: operatorFromEnv(),
      }),
  };

  perHandle.claim = (handle) =>
    claimMember({
      handle,
      ...common(),
      trpc,
      sessionCookieValue: sessionCookieFor(handle),
      operator: operatorFromEnv(),
    });
  perHandle["attest-claimed"] = (handle) =>
    attestClaimed({
      handle,
      ...common(),
      posture,
      adapterGuardOk: guard.ok,
      operator: operatorFromEnv(),
    });

  if (cmd === "seed-azoa") {
    const mode = process.env.UXQA_AZOA_MODE === "claim" ? "claim" : "link";
    const spec = JSON.parse(fs.readFileSync(rest[0], "utf8"));
    const personas = Array.isArray(spec) ? spec : spec.personas;
    personas.forEach((p) => assertQaHandle(p.handle));
    await seedAzoa({
      personas,
      posture,
      log,
      mode,
      run: (step, handle) => perHandle[step](handle),
    });
    return;
  }
  if (!perHandle[cmd])
    throw new Refusal(`unknown azoa command ${JSON.stringify(cmd)}`);
  if (rest.length === 0) throw new Refusal("no handles given");
  rest.forEach(assertQaHandle);
  if (!posture.ok) throw new Refusal(posture.reason);
  for (const handle of rest) await perHandle[cmd](handle);
}

try {
  await main();
} catch (e) {
  if (e instanceof Refusal) {
    console.log(`REFUSED ${e.message}`);
    process.exitCode = 2;
  } else {
    console.log(`ERROR ${String(e?.message ?? e).slice(0, 200)}`);
    process.exitCode = 1;
  }
}
