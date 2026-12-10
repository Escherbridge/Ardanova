// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from "vitest";

import {
  decodePushKey,
  isAllowedPushEndpoint,
  supportsWebPush,
} from "./web-push";

function makeValidVapidPublicKey(): string {
  const raw = new Uint8Array(65);
  raw[0] = 0x04;
  for (let i = 1; i < 65; i += 1) {
    raw[i] = i;
  }
  return Buffer.from(raw)
    .toString("base64")
    .replace(/\+/g, "-")
    .replace(/\//g, "_")
    .replace(/=+$/, "");
}

describe("web-push client helpers", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("decodes a valid 65-byte uncompressed P-256 public key", () => {
    const key = makeValidVapidPublicKey();
    const decoded = decodePushKey(key);
    expect(decoded).toBeInstanceOf(Uint8Array);
    expect(decoded.length).toBe(65);
    expect(decoded[0]).toBe(0x04);
  });

  it("rejects keys with invalid length, prefix, or characters", () => {
    const wrongPrefix = new Uint8Array(65);
    wrongPrefix[0] = 0x02;
    const wrongPrefixB64 = Buffer.from(wrongPrefix).toString("base64url");
    expect(() => decodePushKey(wrongPrefixB64)).toThrow(
      /browser push key is invalid/i,
    );

    const shortKey = Buffer.from(new Uint8Array(32).fill(4)).toString(
      "base64url",
    );
    expect(() => decodePushKey(shortKey)).toThrow(
      /browser push key is invalid/i,
    );

    expect(() => decodePushKey("not!valid*base64")).toThrow(
      /browser push key is invalid/i,
    );
  });

  it("allows only trusted HTTPS push provider endpoints and blocks SSRF/lookalikes", () => {
    expect(
      isAllowedPushEndpoint("https://fcm.googleapis.com/fcm/send/abc123"),
    ).toBe(true);
    expect(
      isAllowedPushEndpoint(
        "https://updates.push.services.mozilla.com/wpush/v2/xyz",
      ),
    ).toBe(true);
    expect(
      isAllowedPushEndpoint("https://web.push.apple.com/QBSomeEndpoint"),
    ).toBe(true);
    expect(
      isAllowedPushEndpoint("https://wns2-bl2p.notify.windows.com/?token=1"),
    ).toBe(true);

    // SSRF, scheme, port, userinfo, fragment, and suffix spoofing checks.
    expect(isAllowedPushEndpoint("http://fcm.googleapis.com/fcm/send/a")).toBe(
      false,
    );
    expect(
      isAllowedPushEndpoint("https://fcm.googleapis.com.evil.com/fcm/send/a"),
    ).toBe(false);
    expect(
      isAllowedPushEndpoint("https://evil-fcm.googleapis.com/fcm/send/a"),
    ).toBe(false);
    expect(
      isAllowedPushEndpoint("https://169.254.169.254/latest/meta-data"),
    ).toBe(false);
    expect(isAllowedPushEndpoint("https://127.0.0.1/push")).toBe(false);
    expect(
      isAllowedPushEndpoint("https://user:pass@fcm.googleapis.com/fcm/send/a"),
    ).toBe(false);
    expect(
      isAllowedPushEndpoint("https://fcm.googleapis.com:8443/fcm/send/a"),
    ).toBe(false);
    expect(
      isAllowedPushEndpoint("https://fcm.googleapis.com/fcm/send/a#frag"),
    ).toBe(false);
    expect(isAllowedPushEndpoint("not-a-url")).toBe(false);
  });

  it("reports Web Push support accurately based on secure context and browser APIs", () => {
    expect(supportsWebPush()).toBe(false);

    vi.stubGlobal("isSecureContext", true);
    vi.stubGlobal("PushManager", vi.fn());
    vi.stubGlobal("Notification", { permission: "default" });
    Object.defineProperty(window.navigator, "serviceWorker", {
      value: {},
      configurable: true,
    });

    expect(supportsWebPush()).toBe(true);
  });
});
