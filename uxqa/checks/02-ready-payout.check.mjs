// Signed-in check of the payout "ready" branch on /portfolio/withdraw (reduced four-field status, AN-1). See uxqa/RUNBOOK.md "Ready member".
// Run: UXQA_CHECK_BASE=https://ardanova-client-production.up.railway.app node --test uxqa/checks/02-ready-payout.check.mjs
// Needs uxqa/.secrets/sessions.json from `adapter.mjs seed uxqa/passes/00-setup/personas.json uxqa/.secrets/sessions.json`.
import assert from "node:assert/strict";
import fs from "node:fs";
import { createRequire } from "node:module";
import path from "node:path";
import { after, before, test } from "node:test";
import { fileURLToPath, pathToFileURL } from "node:url";

const repoRoot = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "..",
  "..",
);
const baseUrl = (
  process.env.UXQA_CHECK_BASE ||
  "https://ardanova-client-production.up.railway.app"
).replace(/\/$/, "");
const sessionsPath =
  process.env.UXQA_SESSIONS ||
  path.join(repoRoot, "uxqa", ".secrets", "sessions.json");

const READY_HANDLE = "qa-ready-member";
const NO_ACCOUNT_HANDLE = "qa-uxqa-smoke";
const SETUP_NEEDED_MESSAGE = "Finish setting up your account to continue."; // money-gate.tsx SETUP_NEEDED_MESSAGE
const DESTINATION_FIELDS = [
  "available",
  "opened",
  "readyToReceive",
  "statusMessage",
]; // contracts.ts destinationSchema
const CLAIM_STEP =
  'Operator step missing: claim the AZOA account for the ready member, see uxqa/RUNBOOK.md "Ready member: first-party claim".';

/** Playwright from UXQA_PLAYWRIGHT, else the local QA harness install, else normal resolution. */
async function importPlaywright() {
  if (process.env.UXQA_PLAYWRIGHT)
    return import(pathToFileURL(process.env.UXQA_PLAYWRIGHT).href);
  try {
    const requireFromHarness = createRequire(
      path.join(repoRoot, ".omc", "qa-harness", "package.json"),
    );
    return import(pathToFileURL(requireFromHarness.resolve("playwright")).href);
  } catch {
    return import("playwright");
  }
}

function loadSession(handle) {
  assert.ok(
    fs.existsSync(sessionsPath),
    `No sessions file at ${sessionsPath}. Run the adapter seed first (uxqa/RUNBOOK.md "Ready member").`,
  );
  const session = JSON.parse(fs.readFileSync(sessionsPath, "utf8")).find(
    (entry) => entry.handle === handle,
  );
  assert.ok(
    session,
    `${handle} is not in ${sessionsPath}. Seed uxqa/passes/00-setup/personas.json, which carries it.`,
  );
  for (const cookie of session.cookies)
    assert.equal(
      cookie.domain,
      new URL(baseUrl).hostname,
      `cookie domain ${cookie.domain} does not match ${baseUrl}`,
    );
  return session;
}

let browser;
before(async () => {
  const playwright = await importPlaywright();
  const { chromium } = playwright.chromium ? playwright : playwright.default;
  browser = await chromium.launch();
});
after(async () => browser?.close());

async function signedInContext(handle) {
  const context = await browser.newContext({
    viewport: { width: 1280, height: 900 },
  });
  await context.addCookies(loadSession(handle).cookies);
  return context;
}

/** One non-batched tRPC query as the signed-in member; returns the transport status and unwrapped payload. */
async function trpcQuery(context, procedure, handle) {
  const input = encodeURIComponent(
    JSON.stringify({ json: { expectedSubject: handle } }),
  );
  const response = await context.request.get(
    `${baseUrl}/api/trpc/${procedure}?input=${input}`,
  );
  const body = await response.json().catch(() => null);
  return {
    status: response.status(),
    data: body?.result?.data?.json,
    error: body?.error?.json,
  };
}

async function openWithdraw(context) {
  const page = await context.newPage();
  const response = await page.goto(`${baseUrl}/portfolio/withdraw`, {
    waitUntil: "load",
  });
  assert.equal(
    response?.status(),
    200,
    `GET /portfolio/withdraw returned ${response?.status()}`,
  );
  await page
    .getByRole("heading", { name: "Cash out" })
    .waitFor({ timeout: 20000 });
  return page;
}

test("ready member: payout status is the reduced four fields and the cash-out form is enabled", async () => {
  const context = await signedInContext(READY_HANDLE);

  const destination = await trpcQuery(
    context,
    "money.cashOutDestination",
    READY_HANDLE,
  );
  assert.ok(
    destination.data,
    `${CLAIM_STEP} Payout destination read for ${READY_HANDLE} failed with HTTP ${destination.status}: ${String(destination.error?.message ?? "no message").slice(0, 160)}`,
  );
  assert.deepEqual(
    Object.keys(destination.data).sort(),
    [...DESTINATION_FIELDS].sort(),
    "payout status must be exactly the four reduced fields (no setup URL, no outstanding-requirement count)",
  );
  assert.equal(typeof destination.data.statusMessage, "string");
  assert.ok(
    destination.data.statusMessage.length > 0,
    "statusMessage is empty",
  );
  assert.equal(
    destination.data.opened,
    true,
    `${CLAIM_STEP} AZOA reports opened=false for ${READY_HANDLE}.`,
  );
  assert.equal(
    destination.data.readyToReceive,
    true,
    `Payout destination not ready to receive for ${READY_HANDLE}: "${destination.data.statusMessage}". Finish the bank step in AZOA (uxqa/RUNBOOK.md "Ready member").`,
  );
  assert.equal(
    destination.data.available,
    true,
    `Cash-out unavailable for ${READY_HANDLE}: "${destination.data.statusMessage}"`,
  );

  const page = await openWithdraw(context);
  // Settled = the gate resolved to setup-needed or to an enabled form control.
  const enabledControl = page.getByLabel("Amount", { exact: true }).first(); // cash-out form field (SDK messages.cashOut.amountLabel)
  await Promise.race([
    page.getByText(SETUP_NEEDED_MESSAGE).waitFor({ timeout: 25000 }),
    enabledControl.waitFor({ timeout: 25000 }),
  ]).catch(() => {});
  assert.equal(
    await page.getByText(SETUP_NEEDED_MESSAGE).count(),
    0,
    `${CLAIM_STEP} The page still says "${SETUP_NEEDED_MESSAGE}" for ${READY_HANDLE}.`,
  );
  assert.ok(
    await enabledControl.isVisible(),
    "cash-out form has no enabled Amount input for the ready member",
  );
  await context.close();
});

test("member with no AZOA account still sees setup-needed, not a form", async () => {
  const context = await signedInContext(NO_ACCOUNT_HANDLE);
  const page = await openWithdraw(context);
  await page.getByText(SETUP_NEEDED_MESSAGE).waitFor({ timeout: 25000 });
  // The page's other forms (signed access link) have their own optional inputs; judge only the cash-out field.
  const amountField = page.getByLabel("Amount", { exact: true });
  assert.equal(
    await amountField.locator(":enabled").count(),
    0,
    "a member with no account must not get an enabled cash-out Amount input",
  );
  assert.ok(
    await page.getByText(SETUP_NEEDED_MESSAGE).isVisible(),
    "setup-needed text is not shown",
  );
  await context.close();
});
