import fs from "node:fs";
import path from "node:path";

import { describe, expect, it } from "vitest";

const CLIENT_ROOT = path.resolve(__dirname, "../../..");
const NODE_MODULES = path.join(CLIENT_ROOT, "node_modules");

function collectTransitiveDeps(roots: string[]): string[] {
  const seen = new Set<string>();
  const stack = [...roots];
  while (stack.length > 0) {
    const pkg = stack.pop();
    if (!pkg || seen.has(pkg)) continue;
    const manifestPath = path.join(NODE_MODULES, pkg, "package.json");
    if (!fs.existsSync(manifestPath)) continue;
    seen.add(pkg);
    const manifest = JSON.parse(fs.readFileSync(manifestPath, "utf8")) as {
      dependencies?: Record<string, string>;
    };
    for (const dep of Object.keys(manifest.dependencies ?? {})) {
      stack.push(dep);
    }
  }
  return [...seen].sort();
}

describe("standalone tracing for /api/realtime", () => {
  it("includes @microsoft/signalr dynamic runtime packages and transitive dependencies", async () => {
    process.env.SKIP_ENV_VALIDATION = "1";
    const mod = (await import("../../../next.config.js")) as {
      default: { outputFileTracingIncludes?: Record<string, string[]> };
    };
    const includes = mod.default.outputFileTracingIncludes?.["/api/realtime"];
    expect(includes).toBeDefined();

    const expected = collectTransitiveDeps([
      "abort-controller",
      "eventsource",
      "fetch-cookie",
      "node-fetch",
      "tough-cookie",
      "ws",
    ]);

    for (const pkg of expected) {
      expect(includes).toContain(`./node_modules/${pkg}/**/*`);
    }
  });
});
