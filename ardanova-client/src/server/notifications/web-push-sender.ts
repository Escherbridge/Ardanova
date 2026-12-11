import "server-only";

import crypto from "node:crypto";

import { decodePushKey } from "~/lib/notifications/web-push";

import { assertPublicHttpsDestination, type DnsLookupImpl } from "./ssrf-guard";

const PUSH_TIMEOUT_MS = 8000;
const RECORD_SIZE = 4096;
const VAPID_TTL_SECONDS = 12 * 60 * 60;

export interface PushTargetSubscription {
  endpoint: string;
  p256dh: string;
  auth: string;
}

export interface WebPushPayload {
  title: string;
  body: string;
  url?: string;
  tag?: string;
}

export interface VapidCredentials {
  publicKey: string;
  privateKey: string;
  subject: string;
}

export interface SendWebPushOptions {
  credentials?: VapidCredentials | null;
  fetchImpl?: typeof fetch;
  lookupImpl?: DnsLookupImpl;
  nowSeconds?: number;
}

export type WebPushSendResult =
  | { ok: true; status: number }
  | { ok: false; status?: number; expired: boolean; reason: string };

function decodeBase64Url(input: string, expectedLength?: number): Buffer {
  const trimmed = input.trim();
  if (!/^[A-Za-z0-9_-]+={0,2}$/.test(trimmed)) {
    throw new Error("Invalid base64url encoding");
  }
  const normalized =
    trimmed.replace(/-/g, "+").replace(/_/g, "/") +
    "=".repeat((4 - (trimmed.length % 4)) % 4);
  const bytes = Buffer.from(normalized, "base64");
  if (expectedLength !== undefined && bytes.length !== expectedLength) {
    throw new Error("Unexpected key byte length");
  }
  return bytes;
}

function encodeBase64Url(data: Uint8Array | Buffer): string {
  return Buffer.from(data)
    .toString("base64")
    .replace(/\+/g, "-")
    .replace(/\//g, "_")
    .replace(/=+$/g, "");
}

/**
 * Generates an RFC 8292 ES256 VAPID Authorization header value using raw
 * base64url uncompressed P-256 public + 32-byte private key coordinates.
 */
export function buildVapidAuthorizationHeader(
  audience: string,
  credentials: VapidCredentials,
  nowSeconds = Math.floor(Date.now() / 1000),
): string {
  const pubBytes = Buffer.from(decodePushKey(credentials.publicKey));
  const privBytes = decodeBase64Url(credentials.privateKey, 32);

  const jwk: crypto.JsonWebKey = {
    kty: "EC",
    crv: "P-256",
    x: encodeBase64Url(pubBytes.subarray(1, 33)),
    y: encodeBase64Url(pubBytes.subarray(33, 65)),
    d: encodeBase64Url(privBytes),
  };

  const privateKey = crypto.createPrivateKey({ key: jwk, format: "jwk" });
  const header = encodeBase64Url(
    Buffer.from(JSON.stringify({ typ: "JWT", alg: "ES256" })),
  );
  const payload = encodeBase64Url(
    Buffer.from(
      JSON.stringify({
        aud: audience,
        exp: nowSeconds + VAPID_TTL_SECONDS,
        sub: credentials.subject,
      }),
    ),
  );
  const signingInput = `${header}.${payload}`;
  const signature = crypto.sign("sha256", Buffer.from(signingInput), {
    key: privateKey,
    dsaEncoding: "ieee-p1363",
  });
  return `vapid t=${signingInput}.${encodeBase64Url(signature)}, k=${credentials.publicKey.trim()}`;
}

/**
 * Encrypts a push payload per RFC 8291 / RFC 8188 (`aes128gcm`) using ECDH P-256 + HKDF-SHA256.
 */
export function encryptWebPushPayload(
  payloadText: string,
  uaPublicKeyB64Url: string,
  authSecretB64Url: string,
): Buffer {
  const uaPublic = Buffer.from(decodePushKey(uaPublicKeyB64Url));
  const authSecret = decodeBase64Url(authSecretB64Url, 16);

  const ecdh = crypto.createECDH("prime256v1");
  ecdh.generateKeys();
  const asPublic = ecdh.getPublicKey(null, "uncompressed");
  const sharedSecret = ecdh.computeSecret(uaPublic);

  const keyInfo = Buffer.concat([
    Buffer.from("WebPush: info\0", "utf8"),
    uaPublic,
    asPublic,
  ]);
  const ikm = Buffer.from(
    crypto.hkdfSync("sha256", sharedSecret, authSecret, keyInfo, 32),
  );

  const salt = crypto.randomBytes(16);
  const cek = Buffer.from(
    crypto.hkdfSync(
      "sha256",
      ikm,
      salt,
      Buffer.from("Content-Encoding: aes128gcm\0", "utf8"),
      16,
    ),
  );
  const nonce = Buffer.from(
    crypto.hkdfSync(
      "sha256",
      ikm,
      salt,
      Buffer.from("Content-Encoding: nonce\0", "utf8"),
      12,
    ),
  );

  const plaintextBytes = Buffer.from(payloadText, "utf8");
  if (plaintextBytes.length > RECORD_SIZE - 18) {
    throw new Error("Push payload exceeds maximum single-record length.");
  }
  const plaintext = Buffer.concat([plaintextBytes, Buffer.from([0x02])]);

  const cipher = crypto.createCipheriv("aes-128-gcm", cek, nonce);
  const encrypted = Buffer.concat([
    cipher.update(plaintext),
    cipher.final(),
    cipher.getAuthTag(),
  ]);

  const header = Buffer.alloc(21 + asPublic.length);
  salt.copy(header, 0);
  header.writeUInt32BE(RECORD_SIZE, 16);
  header.writeUInt8(asPublic.length, 20);
  asPublic.copy(header, 21);

  return Buffer.concat([header, encrypted]);
}

export function readVapidCredentialsFromEnv(
  envSource: Readonly<Record<string, string | undefined>> = process.env,
): VapidCredentials | null {
  const publicKey = envSource.WEB_PUSH_VAPID_PUBLIC_KEY?.trim();
  const privateKey = envSource.WEB_PUSH_VAPID_PRIVATE_KEY?.trim();
  const subject = envSource.WEB_PUSH_VAPID_SUBJECT?.trim();
  if (!publicKey || !privateKey || !subject) return null;
  if (
    /[\r\n\u0000-\u001f\u007f]/.test(subject) ||
    (!subject.startsWith("mailto:") && !subject.startsWith("https://"))
  ) {
    return null;
  }
  try {
    decodePushKey(publicKey);
    decodeBase64Url(privateKey, 32);
    return { publicKey, privateKey, subject };
  } catch {
    return null;
  }
}

/**
 * Encrypts and sends a Web Push notification to one validated subscription.
 * Marks 404/410 push responses as `expired: true` so the caller can revoke them.
 */
export async function sendWebPushNotification(
  subscription: PushTargetSubscription,
  payload: WebPushPayload,
  options: SendWebPushOptions = {},
): Promise<WebPushSendResult> {
  const credentials =
    options.credentials !== undefined
      ? options.credentials
      : readVapidCredentialsFromEnv();
  if (!credentials) {
    return {
      ok: false,
      expired: false,
      reason: "Push delivery is not configured.",
    };
  }

  let destination: URL;
  try {
    destination = await assertPublicHttpsDestination(subscription.endpoint, {
      enforcePushAllowlist: true,
      lookupImpl: options.lookupImpl,
    });
  } catch {
    return {
      ok: false,
      expired: true,
      reason: "Invalid or unsafe push subscription endpoint.",
    };
  }

  let body: Buffer;
  let authHeader: string;
  try {
    const serialized = JSON.stringify({
      title: payload.title,
      body: payload.body,
      url: payload.url ?? "/settings/notifications",
      tag: payload.tag ?? "ardanova-alert",
    });
    body = encryptWebPushPayload(
      serialized,
      subscription.p256dh,
      subscription.auth,
    );
    authHeader = buildVapidAuthorizationHeader(
      destination.origin,
      credentials,
      options.nowSeconds,
    );
  } catch {
    return {
      ok: false,
      expired: true,
      reason: "Push subscription keys could not be encrypted.",
    };
  }

  const fetchImpl = options.fetchImpl ?? fetch;
  try {
    const response = await fetchImpl(destination.toString(), {
      method: "POST",
      headers: {
        Authorization: authHeader,
        "Content-Encoding": "aes128gcm",
        "Content-Type": "application/octet-stream",
        TTL: "86400",
      },
      body: new Uint8Array(body),
      redirect: "error",
      signal: AbortSignal.timeout(PUSH_TIMEOUT_MS),
    });

    if (response.status >= 200 && response.status < 300) {
      return { ok: true, status: response.status };
    }
    return {
      ok: false,
      status: response.status,
      expired: response.status === 404 || response.status === 410,
      reason: `Push service returned HTTP ${response.status}.`,
    };
  } catch {
    return {
      ok: false,
      expired: false,
      reason: "Push delivery request failed.",
    };
  }
}
