// ArdaNova session adapter: guard | seed <personas.json> <out.json> [--azoa] | link <handle> | rows <query> <handle> | azoa-register|azoa-attest|azoa-link <handle...>
// Contract + refusal rules: ux-qa-research reference/session-adapters.md; see uxqa/study.md.
import fs from "node:fs";
import path from "node:path";
import { spawnSync } from "node:child_process";
import { fileURLToPath } from "node:url";
import {
  QA_HANDLE_RULE as HANDLE_RULE,
  Refusal,
  resolveSeedRole,
} from "./guards.mjs";
import { buildRowsScript } from "./rows-queries.mjs";
import {
  AZOA_SERVICE,
  BASE,
  GUARD_FIELD,
  GUARD_VALUE,
  RAILWAY_ENVIRONMENT as AZOA_RAILWAY_ENVIRONMENT,
  SESSION_COOKIE_NAME,
  checkGuard,
} from "./target.mjs";

const adapterDir = path.dirname(fileURLToPath(import.meta.url));
// Directory linked to the Railway project (`railway run` reads the link from cwd).
const RAILWAY_RUN_DIR = process.env.UXQA_RAILWAY_DIR || "C:/tmp/rw-azoa";

// Railway coordinates (read-only CLI usage only: `railway ssh` into the one
// service this study is allowed to touch). See uxqa/RUNBOOK.md for provenance.
const RAILWAY_PROJECT = "a876ca12-bbf8-4c84-bce7-2c4268f3296c";
const RAILWAY_ENVIRONMENT = "3443bd75-e5e6-4bf9-9795-a7f2ae809b14";
const RAILWAY_SERVICE = "9e73d11b-07aa-41e9-bc3a-38b92c480d94";
// The Railway environment is literally named "production" (the study target is
// the released env used for QA, per uxqa/study.md) - this is the in-container
// half of the two-guard check; DEPLOYMENT_KEY is the other half.
const EXPECTED_RAILWAY_ENV_NAME = "production";

// Auth.js v5 config (ardanova-client/src/server/auth/config.ts): session.strategy
// "jwt", cookie name below. The `salt` Auth.js uses for key derivation is the
// cookie name itself (v5 requirement - see @auth/core/jwt.js `getDerivedEncryptionKey`).
const SESSION_COOKIE_DOMAIN = "ardanova-client-production.up.railway.app";
const SESSION_MAX_AGE_SECONDS = 7 * 24 * 60 * 60;

async function guard() {
  const result = await checkGuard();
  if (!result.ok) {
    console.log(`REFUSED ${result.reason}`);
    process.exitCode = 2;
    return;
  }
  console.log(
    `OK ${GUARD_FIELD}=${GUARD_VALUE} commit=${result.body.commit ?? "unknown"}`,
  );
}

// Pushes `scriptText` over stdin to a /tmp file inside the Ardanova-Client
// container and runs it with node, then removes it. Secrets never touch argv;
// only this process's in-memory stdout buffer sees the result (never echoed).
function runInContainer(scriptText, remoteName, timeoutMs) {
  const remoteCmd = `cat > /tmp/${remoteName} && node /tmp/${remoteName}; rc=$?; rm -f /tmp/${remoteName}; exit $rc`;
  const cmdLine = `railway ssh --project "${RAILWAY_PROJECT}" --environment "${RAILWAY_ENVIRONMENT}" --service "${RAILWAY_SERVICE}" -- sh -c "${remoteCmd.replace(/"/g, '\\"')}"`;
  return spawnSync(cmdLine, {
    shell: true,
    input: scriptText,
    encoding: "utf8",
    timeout: timeoutMs,
    maxBuffer: 10 * 1024 * 1024,
  });
}

// Builds the in-container CommonJS script: re-checks the guard from inside,
// upserts each qa-* User by id (idempotent), and mints a real Auth.js v5
// session JWE per persona using pure node:crypto (no jose/@auth/core needed -
// the standalone build's node_modules does not carry them as externals; this
// re-implements @auth/core/jwt.js `encode()` exactly - verified by round-trip
// through the real `decode()` before shipping, see report).
function buildSeedScript(personas) {
  return `'use strict';
const { PrismaClient } = require('/app/node_modules/@prisma/client');
const crypto = require('node:crypto');

const GUARD_VALUE = ${JSON.stringify(GUARD_VALUE)};
const EXPECTED_RAILWAY_ENV = ${JSON.stringify(EXPECTED_RAILWAY_ENV_NAME)};
const COOKIE_NAME = ${JSON.stringify(SESSION_COOKIE_NAME)};
const MAX_AGE_SECONDS = ${SESSION_MAX_AGE_SECONDS};
const HANDLE_RULE = /^qa-[a-z0-9-]+$/;
const PERSONAS = ${JSON.stringify(personas)};

// Thrown by refuse() and caught in the IIFE below so Prisma always gets a
// clean $disconnect() and the process exits via exitCode (not process.exit())
// - forcing immediate exit here has crashed libuv on Node+Windows when any
// async handle (fetch/timers/engine sockets) is still open; letting the event
// loop drain naturally is the reliable path (verified locally, see report).
class Refusal extends Error {}
function refuse(msg) {
  console.log('REFUSED ' + msg);
  throw new Refusal(msg);
}

function deriveEncryptionKey(secret, salt) {
  const info = 'Auth.js Generated Encryption Key (' + salt + ')';
  return Buffer.from(crypto.hkdfSync('sha256', Buffer.from(secret, 'utf8'), Buffer.from(salt, 'utf8'), Buffer.from(info, 'utf8'), 64));
}

// Mirrors @auth/core/jwt.js encode(): JWE alg "dir", enc "A256CBC-HS512"
// (RFC 7518 Sec 5.2.2.1 AES_256_CBC_HMAC_SHA512). Key K (64 bytes) splits into
// MAC_KEY = K[0:32], ENC_KEY = K[32:64]; tag = HMAC-SHA512(MAC_KEY, AAD||IV||CT||AL)[0:32].
function encodeAuthJwt(claims, secret, salt, maxAgeSeconds) {
  const key = deriveEncryptionKey(secret, salt);
  const macKey = key.subarray(0, 32);
  const encKey = key.subarray(32, 64);
  const now = Math.floor(Date.now() / 1000);
  const payload = { ...claims, iat: now, exp: now + maxAgeSeconds, jti: crypto.randomUUID() };
  const header = { alg: 'dir', enc: 'A256CBC-HS512' };
  const headerB64 = Buffer.from(JSON.stringify(header), 'utf8').toString('base64url');
  const aad = Buffer.from(headerB64, 'ascii');
  const iv = crypto.randomBytes(16);
  const cipher = crypto.createCipheriv('aes-256-cbc', encKey, iv);
  const ciphertext = Buffer.concat([cipher.update(Buffer.from(JSON.stringify(payload), 'utf8')), cipher.final()]);
  const alBuf = Buffer.alloc(8);
  alBuf.writeBigUInt64BE(BigInt(aad.length * 8));
  const tag = crypto.createHmac('sha512', macKey).update(Buffer.concat([aad, iv, ciphertext, alBuf])).digest().subarray(0, 32);
  return [headerB64, '', iv.toString('base64url'), ciphertext.toString('base64url'), tag.toString('base64url')].join('.');
}

const prisma = new PrismaClient();

(async () => {
  try {
    // In-container guard: the public /api/health check already ran locally;
    // this re-checks the container's own identity before any write (two
    // failure modes - local public identity, in-container private identity).
    if (process.env.RAILWAY_ENVIRONMENT_NAME !== EXPECTED_RAILWAY_ENV || process.env.DEPLOYMENT_KEY !== GUARD_VALUE) {
      refuse('in-container guard mismatch (RAILWAY_ENVIRONMENT_NAME=' + process.env.RAILWAY_ENVIRONMENT_NAME + ')');
    }
    if (!process.env.AUTH_SECRET) refuse('AUTH_SECRET missing in container');

    const out = [];
    for (const persona of PERSONAS) {
      if (!HANDLE_RULE.test(persona.handle)) refuse('bad handle reached container: ' + persona.handle);
      const email = persona.handle + '@qa.ardanova.test';
      const name = persona.name ?? persona.handle;
      const userType = persona.seed?.userType ?? 'SUPPORTER';
      const isVerified = persona.seed?.isVerified ?? false;
      const verificationLevel = persona.seed?.verificationLevel ?? 'ANONYMOUS';
      if (persona.resolvedRole === 'ADMIN' && !/^qa-operator-[a-z0-9-]+$/.test(persona.handle)) refuse('ADMIN role reached container for ' + persona.handle);
      const data = { email, name, role: persona.resolvedRole, userType, isVerified, verificationLevel };
      // Handoff begin needs a verified email (see uxqa/RUNBOOK.md ready-member procedure); set only on request, qa-* rows only.
      if (persona.seed?.emailVerified === true) data.emailVerified = new Date();
      const user = await prisma.user.upsert({
        where: { id: persona.handle },
        update: data,
        create: { id: persona.handle, ...data },
      });
      const value = encodeAuthJwt(
        { id: user.id, email: user.email, name: user.name, role: user.role, userType: user.userType, isVerified: user.isVerified, verificationLevel: user.verificationLevel },
        process.env.AUTH_SECRET,
        COOKIE_NAME,
        MAX_AGE_SECONDS,
      );
      out.push({ handle: persona.handle, value });
    }
    console.log('SESSIONS ' + JSON.stringify(out));
  } catch (e) {
    if (e instanceof Refusal) {
      process.exitCode = 2;
    } else {
      console.log('ERROR ' + String(e?.message ?? e).slice(0, 300));
      process.exitCode = 1;
    }
  } finally {
    await prisma.$disconnect();
  }
})();
`;
}

function extractLine(stdout, prefix) {
  if (!stdout) return null;
  for (const line of stdout.split("\n")) {
    if (line.startsWith(prefix)) return line.slice(prefix.length);
  }
  return null;
}

async function seed(personasPath, outPath, flags = []) {
  const guardResult = await checkGuard();
  if (!guardResult.ok) {
    console.log(`REFUSED ${guardResult.reason}`);
    process.exitCode = 2;
    return;
  }

  // The plugin writes {personas:[...], lanes:[...]} (pass.generic.js, both template
  // adapters); a bare array (hand-written smoke files) stays accepted.
  const personasSpec = JSON.parse(fs.readFileSync(personasPath, "utf8"));
  const personas = Array.isArray(personasSpec)
    ? personasSpec
    : personasSpec.personas;
  if (!Array.isArray(personas)) {
    console.log("REFUSED personas file has no personas array");
    process.exitCode = 2;
    return;
  }
  const bad = personas.filter((p) => !HANDLE_RULE.test(p.handle));
  if (bad.length) {
    console.log(
      `REFUSED non-persona handles: ${bad.map((p) => p.handle).join(", ")}`,
    );
    process.exitCode = 2;
    return;
  }
  if (personas.length === 0) {
    console.log("REFUSED empty personas file");
    process.exitCode = 2;
    return;
  }

  try {
    for (const p of personas) p.resolvedRole = resolveSeedRole(p);
  } catch (e) {
    if (!(e instanceof Refusal)) throw e;
    console.log(`REFUSED ${e.message}`);
    process.exitCode = 2;
    return;
  }

  const remoteName = `uxqa-seed-${process.pid}-${Date.now()}.cjs`;
  const script = buildSeedScript(personas);
  const timeoutMs = Math.max(60_000, personas.length * 5_000);
  const res = runInContainer(script, remoteName, timeoutMs);

  if (res.error) {
    console.log(
      `REFUSED railway ssh failed to run (${res.error.code ?? res.error.message})`,
    );
    process.exitCode = 1;
    return;
  }

  const refused = extractLine(res.stdout, "REFUSED ");
  if (refused !== null) {
    console.log(`REFUSED ${refused}`);
    process.exitCode = 2;
    return;
  }
  const errored = extractLine(res.stdout, "ERROR ");
  if (errored !== null) {
    console.log(`REFUSED in-container seed error: ${errored}`);
    process.exitCode = 1;
    return;
  }

  const sessionsLine = extractLine(res.stdout, "SESSIONS ");
  if (sessionsLine === null || res.status !== 0) {
    console.log(
      "REFUSED in-container seed produced no SESSIONS line (unexpected failure)",
    );
    process.exitCode = 1;
    return;
  }

  let minted;
  try {
    minted = JSON.parse(sessionsLine);
  } catch {
    console.log(
      "REFUSED in-container seed produced an unparsable SESSIONS line",
    );
    process.exitCode = 1;
    return;
  }

  const sessionsOut = minted.map(({ handle, value }) => ({
    handle,
    cookies: [
      {
        name: SESSION_COOKIE_NAME,
        value,
        domain: SESSION_COOKIE_DOMAIN,
        path: "/",
        secure: true,
        httpOnly: true,
      },
    ],
  }));

  // Sessions are live credentials: owner-only dir and file (no-op on NTFS, real on POSIX).
  fs.mkdirSync(path.dirname(outPath), { recursive: true, mode: 0o700 });
  fs.writeFileSync(outPath, JSON.stringify(sessionsOut, null, 2), {
    mode: 0o600,
  });
  try {
    fs.chmodSync(outPath, 0o600);
  } catch {
    /* pre-existing looser file on exotic fs */
  }
  console.log(`SEEDED ${sessionsOut.length}`);
  if (flags.includes("--azoa")) {
    const modeIndex = flags.indexOf("--mode");
    const mode = modeIndex >= 0 ? flags[modeIndex + 1] : "link";
    if (!["link", "claim"].includes(mode)) {
      console.log("REFUSED --mode must be link or claim");
      process.exitCode = 2;
      return;
    }
    azoaCommand("seed-azoa", [personasPath], {
      withOperator: true,
      sessionsPath: path.resolve(outPath),
      mode,
    });
  }
}

// G2-G5: runs azoa-runner.mjs. Operator-credentialed commands run under `railway run` against the
// azoa-api service, so the credential reaches the child's environment only (never argv/stdout/disk).
function azoaCommand(runnerCmd, args, { withOperator, sessionsPath, mode }) {
  const runner = path.join(adapterDir, "azoa-runner.mjs");
  const handleArgs = runnerCmd === "seed-azoa" ? [] : args;
  if (handleArgs.length === 0 && runnerCmd !== "seed-azoa") {
    console.log("REFUSED no handles given");
    process.exitCode = 2;
    return;
  }
  const badHandle = handleArgs.find((h) => !HANDLE_RULE.test(h));
  if (badHandle !== undefined) {
    console.log("REFUSED non-persona handle");
    process.exitCode = 2;
    return;
  }
  // railway is a .cmd shim on Windows, so that branch needs a shell; every token is a constant or a handle already matched by HANDLE_RULE / a quoted path.
  const quoted = (value) => `"${String(value).replace(/"/g, '\\"')}"`;
  const tokens = [process.execPath, runner, runnerCmd, ...args]
    .map(quoted)
    .join(" ");
  const res = withOperator
    ? spawnSync(
        `railway run --service ${AZOA_SERVICE} --environment ${AZOA_RAILWAY_ENVIRONMENT} -- ${tokens}`,
        {
          cwd: RAILWAY_RUN_DIR,
          env: {
            ...process.env,
            ...(sessionsPath ? { UXQA_SESSIONS: sessionsPath } : {}),
            ...(mode ? { UXQA_AZOA_MODE: mode } : {}),
          },
          stdio: "inherit",
          timeout: 15 * 60_000,
          shell: true,
        },
      )
    : spawnSync(process.execPath, [runner, runnerCmd, ...args], {
        stdio: "inherit",
        timeout: 15 * 60_000,
      });
  if (res.error) {
    console.log(
      `REFUSED azoa runner failed to start (${res.error.code ?? res.error.message})`,
    );
    process.exitCode = 1;
  } else if (res.status) {
    process.exitCode = res.status;
  }
}

// G6: coordinator-only named SELECT; output restricted to the persona's own qa-* rows.
async function rows(queryName, handle) {
  let script;
  try {
    script = buildRowsScript(queryName, handle);
  } catch (e) {
    console.log(`REFUSED ${e.message}`);
    process.exitCode = 2;
    return;
  }
  const guardResult = await checkGuard();
  if (!guardResult.ok) {
    console.log(`REFUSED ${guardResult.reason}`);
    process.exitCode = 2;
    return;
  }
  const res = runInContainer(
    script,
    `uxqa-rows-${process.pid}-${Date.now()}.cjs`,
    60_000,
  );
  const line = extractLine(res.stdout, "ROWS ");
  if (line === null) {
    console.log(
      `REFUSED rows query produced no ROWS line ${extractLine(res.stdout, "ERROR ") ?? ""}`.trim(),
    );
    process.exitCode = 1;
    return;
  }
  console.log(line);
}

async function link(handle) {
  if (!HANDLE_RULE.test(handle ?? "")) {
    console.log("REFUSED bad handle");
    process.exitCode = 2;
    return;
  }
  // Auth.js v5 here is JWT-strategy + cookie-only; there is no app route that
  // accepts an externally-minted token/code via URL and sets the session
  // cookie for a human browser (checked: no impersonation/magic-link route in
  // ardanova-client/src). Minting a cookie value is not a usable "link" - a
  // human cannot attach an HttpOnly cookie by visiting a URL. Per the
  // adapter's refusal contract, this needs new app support we're not allowed
  // to add (uxqa/** only; no ardanova-client/src changes).
  console.log("REFUSED link requires app support");
  process.exitCode = 2;
}

async function main() {
  const [, , cmd, a, b, ...more] = process.argv;
  const azoaHandles = process.argv.slice(3);
  if (cmd === "guard") await guard();
  else if (cmd === "seed") await seed(a, b, more);
  else if (cmd === "link") await link(a);
  else if (cmd === "rows") await rows(a, b);
  else if (cmd === "azoa-register")
    azoaCommand("register", azoaHandles, { withOperator: false });
  else if (cmd === "azoa-attest")
    azoaCommand("attest", azoaHandles, { withOperator: true });
  else if (cmd === "azoa-link")
    azoaCommand("link", azoaHandles, { withOperator: true });
  else if (cmd === "azoa-claim")
    azoaCommand("claim", azoaHandles, { withOperator: true });
  else if (cmd === "azoa-attest-claimed")
    azoaCommand("attest-claimed", azoaHandles, { withOperator: true });
  else {
    console.log("REFUSED unknown command");
    process.exitCode = 2;
  }
}

await main();
