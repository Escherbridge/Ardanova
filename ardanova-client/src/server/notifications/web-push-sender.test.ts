import crypto from "node:crypto";

import { describe, expect, it, vi } from "vitest";

vi.mock("server-only", () => ({}));

import {
  buildVapidAuthorizationHeader,
  encryptWebPushPayload,
  sendWebPushNotification,
} from "./web-push-sender";

function toBase64Url(buf: Buffer | Uint8Array): string {
  return Buffer.from(buf)
    .toString("base64")
    .replace(/\+/g, "-")
    .replace(/\//g, "_")
    .replace(/=+$/g, "");
}

function generateRawP256Pair() {
  const { publicKey, privateKey } = crypto.generateKeyPairSync("ec", {
    namedCurve: "P-256",
  });
  const pubJwk = publicKey.export({ format: "jwk" }) as {
    x: string;
    y: string;
  };
  const privJwk = privateKey.export({ format: "jwk" }) as { d: string };
  const pubRaw = Buffer.concat([
    Buffer.from([0x04]),
    Buffer.from(pubJwk.x, "base64url"),
    Buffer.from(pubJwk.y, "base64url"),
  ]);
  return {
    publicKeyObj: publicKey,
    publicKeyB64Url: toBase64Url(pubRaw),
    privateKeyB64Url: privJwk.d,
  };
}

describe("web-push-sender", () => {
  it("builds a verifiable ES256 VAPID Authorization header", () => {
    const serverKeys = generateRawP256Pair();
    const header = buildVapidAuthorizationHeader(
      "https://fcm.googleapis.com",
      {
        publicKey: serverKeys.publicKeyB64Url,
        privateKey: serverKeys.privateKeyB64Url,
        subject: "mailto:support@ardanova.com",
      },
      1_700_000_000,
    );

    expect(header.startsWith("vapid t=")).toBe(true);
    const [tokenPart = "", keyPart = ""] = header
      .slice("vapid t=".length)
      .split(", k=");
    expect(keyPart).toBe(serverKeys.publicKeyB64Url);

    const [hdr = "", payload = "", sig = ""] = tokenPart.split(".");
    const parsedPayload = JSON.parse(
      Buffer.from(payload, "base64url").toString("utf8"),
    ) as { aud: string; exp: number; sub: string };
    expect(parsedPayload).toEqual({
      aud: "https://fcm.googleapis.com",
      exp: 1_700_043_200,
      sub: "mailto:support@ardanova.com",
    });

    const verified = crypto.verify(
      "sha256",
      Buffer.from(`${hdr}.${payload}`),
      { key: serverKeys.publicKeyObj, dsaEncoding: "ieee-p1363" },
      Buffer.from(sig, "base64url"),
    );
    expect(verified).toBe(true);
  });

  it("encrypts payload into valid RFC 8291 aes128gcm framing", () => {
    const uaKeys = generateRawP256Pair();
    const auth = toBase64Url(crypto.randomBytes(16));
    const frame = encryptWebPushPayload(
      JSON.stringify({ title: "Hello", body: "World" }),
      uaKeys.publicKeyB64Url,
      auth,
    );

    // 16B salt + 4B record size (4096) + 1B idlen (65) + 65B uncompressed P-256 key = 86B header
    expect(frame.readUInt32BE(16)).toBe(4096);
    expect(frame.readUInt8(20)).toBe(65);
    expect(frame.readUInt8(21)).toBe(0x04);
    expect(frame.length).toBeGreaterThan(86 + 16);
  });

  it("marks 410 Gone push responses as expired and enforces HTTPS allowlist", async () => {
    const serverKeys = generateRawP256Pair();
    const uaKeys = generateRawP256Pair();
    const auth = toBase64Url(crypto.randomBytes(16));

    const credentials = {
      publicKey: serverKeys.publicKeyB64Url,
      privateKey: serverKeys.privateKeyB64Url,
      subject: "mailto:support@ardanova.com",
    };

    const blocked = await sendWebPushNotification(
      {
        endpoint: "https://127.0.0.1/push",
        p256dh: uaKeys.publicKeyB64Url,
        auth,
      },
      { title: "t", body: "b" },
      { credentials },
    );
    expect(blocked).toMatchObject({ ok: false, expired: true });

    const fetchImpl = vi
      .fn<typeof fetch>()
      .mockResolvedValue(new Response(null, { status: 410 }));
    const lookupImpl = vi
      .fn()
      .mockResolvedValue([{ address: "142.250.72.206", family: 4 }]);

    const gone = await sendWebPushNotification(
      {
        endpoint: "https://fcm.googleapis.com/fcm/send/abc",
        p256dh: uaKeys.publicKeyB64Url,
        auth,
      },
      { title: "Alert", body: "Check task" },
      { credentials, fetchImpl, lookupImpl, nowSeconds: 1_700_000_000 },
    );
    expect(gone).toEqual({
      ok: false,
      status: 410,
      expired: true,
      reason: "Push service returned HTTP 410.",
    });
    expect(fetchImpl).toHaveBeenCalledTimes(1);
    const firstCall = fetchImpl.mock.calls[0];
    expect(firstCall?.[1]?.redirect).toBe("error");
  });
});
