import fs from "node:fs";
import path from "node:path";

import { describe, expect, it } from "vitest";

import manifest from "./manifest";

const PUBLIC_DIR = path.resolve(__dirname, "../../public");

describe("PWA web app manifest", () => {
  it("exposes installable metadata and valid public icon assets", () => {
    const result = manifest();

    expect(result.name).toBe("ArdaNova");
    expect(result.short_name).toBe("ArdaNova");
    expect(result.start_url).toBe("/dashboard");
    expect(result.scope).toBe("/");
    expect(result.display).toBe("standalone");
    expect(result.background_color).toBe("#f4efeb");
    expect(result.theme_color).toBe("#151513");
    expect(result.icons?.length).toBeGreaterThanOrEqual(2);

    for (const icon of result.icons ?? []) {
      const iconPath = path.join(PUBLIC_DIR, icon.src.replace(/^\/+/, ""));
      expect(fs.existsSync(iconPath)).toBe(true);
    }

    expect(fs.existsSync(path.join(PUBLIC_DIR, "sw.js"))).toBe(true);
  });
});
