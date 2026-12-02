// uxqa/.secrets/azoa.json: per-handle AZOA account id + the generated node password (gitignored, 0600).
import fs from "node:fs";
import path from "node:path";

export function readStore(file) {
  try {
    return JSON.parse(fs.readFileSync(file, "utf8"));
  } catch (e) {
    if (e.code === "ENOENT") return {};
    throw e;
  }
}

export function writeStore(file, data) {
  fs.mkdirSync(path.dirname(file), { recursive: true, mode: 0o700 });
  fs.writeFileSync(file, JSON.stringify(data, null, 2), { mode: 0o600 });
  try {
    fs.chmodSync(file, 0o600);
  } catch {
    /* no-op on NTFS */
  }
}

export function updateEntry(file, handle, patch) {
  const store = readStore(file);
  store[handle] = { ...(store[handle] ?? {}), ...patch };
  writeStore(file, store);
}
