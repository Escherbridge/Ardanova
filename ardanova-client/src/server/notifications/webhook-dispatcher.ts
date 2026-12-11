import "server-only";

import crypto from "node:crypto";

import { assertPublicHttpsDestination, type DnsLookupImpl } from "./ssrf-guard";

export const WEBHOOK_EVENT_CATALOG = [
  "notification.created",
  "proposal.created",
  "task.claimed",
  "project.funded",
  "webhook.test",
] as const;

export type WebhookEventType = (typeof WEBHOOK_EVENT_CATALOG)[number];

export const MAX_WEBHOOK_PAYLOAD_BYTES = 256 * 1024;
const WEBHOOK_TIMEOUT_MS = 10_000;
const ENVELOPE_VERSION = "v1";
const HKDF_SALT = Buffer.from("ardanova-webhook-secret-v1", "utf8");
const HKDF_INFO = Buffer.from("aes-256-gcm", "utf8");

export interface WebhookCryptoOptions {
  secretMaterial?: string;
  iv?: Buffer;
}

export interface DeliverWebhookInput {
  targetUrl: string;
  signingSecret: string;
  eventType: string;
  eventId: string;
  deliveryId: string;
  rawBody: string;
  lookupImpl?: DnsLookupImpl;
  fetchImpl?: typeof fetch;
  nowSeconds?: number;
}

export type WebhookDeliveryAttemptResult =
  | { ok: true; status: number }
  | { ok: false; status?: number; error: string };

function encodeBase64Url(buf: Buffer): string {
  return buf
    .toString("base64")
    .replace(/\+/g, "-")
    .replace(/\//g, "_")
    .replace(/=+$/g, "");
}

function decodeBase64Url(input: string, expectedLength?: number): Buffer {
  const trimmed = input.trim();
  if (!/^[A-Za-z0-9_-]+$/.test(trimmed)) {
    throw new Error("Invalid base64url secret segment");
  }
  const normalized =
    trimmed.replace(/-/g, "+").replace(/_/g, "/") +
    "=".repeat((4 - (trimmed.length % 4)) % 4);
  const bytes = Buffer.from(normalized, "base64");
  if (expectedLength !== undefined && bytes.length !== expectedLength) {
    throw new Error("Unexpected secret segment length");
  }
  return bytes;
}

function deriveEncryptionKey(secretMaterial?: string): Buffer {
  const raw =
    secretMaterial?.trim() ||
    process.env.WEBHOOK_SECRET_KEY?.trim() ||
    process.env.AUTH_SECRET?.trim() ||
    "";
  const byteLength = Buffer.byteLength(raw, "utf8");
  if (byteLength < 32) {
    throw new Error(
      "WEBHOOK_SECRET_KEY or AUTH_SECRET (>= 32 bytes) is required to protect webhook secrets.",
    );
  }
  return Buffer.from(
    crypto.hkdfSync(
      "sha256",
      Buffer.from(raw, "utf8"),
      HKDF_SALT,
      HKDF_INFO,
      32,
    ),
  );
}

/**
 * Returns true when server encryption key material for webhook secrets is available.
 */
export function isWebhookCryptoConfigured(
  envSource: Readonly<Record<string, string | undefined>> = process.env,
): boolean {
  const raw =
    envSource.WEBHOOK_SECRET_KEY?.trim() || envSource.AUTH_SECRET?.trim() || "";
  return Buffer.byteLength(raw, "utf8") >= 32;
}

/**
 * Generates a fresh 32-byte URL-safe webhook signing secret and its display prefix.
 */
export function generateWebhookSigningSecret(): {
  secret: string;
  prefix: string;
} {
  const secret = `whsec_${encodeBase64Url(crypto.randomBytes(32))}`;
  return { secret, prefix: secret.slice(0, 12) };
}

/**
 * Encrypts a webhook signing secret using the cross-language HKDF-SHA256 + AES-256-GCM contract:
 * `v1.<b64u(iv12)>.<b64u(ciphertext)>.<b64u(tag16)>` with AAD `${ownerUserId}:${scopeId}`.
 */
export function encryptWebhookSecret(
  plaintextSecret: string,
  ownerUserId: string,
  scopeId: string,
  options: WebhookCryptoOptions = {},
): string {
  const key = deriveEncryptionKey(options.secretMaterial);
  const iv = options.iv ?? crypto.randomBytes(12);
  if (iv.length !== 12) {
    throw new Error("Webhook encryption IV must be 12 bytes.");
  }
  const aad = Buffer.from(`${ownerUserId}:${scopeId}`, "utf8");
  const cipher = crypto.createCipheriv("aes-256-gcm", key, iv);
  cipher.setAAD(aad);
  const ciphertext = Buffer.concat([
    cipher.update(plaintextSecret, "utf8"),
    cipher.final(),
  ]);
  const tag = cipher.getAuthTag();
  return `${ENVELOPE_VERSION}.${encodeBase64Url(iv)}.${encodeBase64Url(ciphertext)}.${encodeBase64Url(tag)}`;
}

/**
 * Decrypts a stored `v1.` webhook signing secret envelope bound to `${ownerUserId}:${scopeId}`.
 */
export function decryptWebhookSecret(
  envelope: string,
  ownerUserId: string,
  scopeId: string,
  options: WebhookCryptoOptions = {},
): string {
  const parts = envelope.split(".");
  const [version, ivSeg, ctSeg, tagSeg] = parts;
  if (
    parts.length !== 4 ||
    version !== ENVELOPE_VERSION ||
    !ivSeg ||
    !ctSeg ||
    !tagSeg
  ) {
    throw new Error("Unsupported encrypted webhook secret format.");
  }
  const key = deriveEncryptionKey(options.secretMaterial);
  const iv = decodeBase64Url(ivSeg, 12);
  const ciphertext = decodeBase64Url(ctSeg);
  const tag = decodeBase64Url(tagSeg, 16);
  const aad = Buffer.from(`${ownerUserId}:${scopeId}`, "utf8");

  const decipher = crypto.createDecipheriv("aes-256-gcm", key, iv);
  decipher.setAAD(aad);
  decipher.setAuthTag(tag);
  const plaintext = Buffer.concat([
    decipher.update(ciphertext),
    decipher.final(),
  ]);
  return plaintext.toString("utf8");
}

/**
 * Computes `t=<unixSeconds>,v1=<hex(HMAC-SHA256(secret, "<unixSeconds>.<rawBody>"))>`.
 */
export function signWebhookPayload(
  signingSecret: string,
  rawBody: string,
  timestampSeconds: number,
): string {
  const signedMessage = `${timestampSeconds}.${rawBody}`;
  const digest = crypto
    .createHmac("sha256", Buffer.from(signingSecret, "utf8"))
    .update(signedMessage, "utf8")
    .digest("hex");
  return `t=${timestampSeconds},v1=${digest}`;
}

/**
 * Validates destination safety and sends a signed webhook POST without following redirects.
 */
export async function deliverWebhookRequest(
  input: DeliverWebhookInput,
): Promise<WebhookDeliveryAttemptResult> {
  if (Buffer.byteLength(input.rawBody, "utf8") > MAX_WEBHOOK_PAYLOAD_BYTES) {
    return { ok: false, error: "Webhook payload exceeds 256 KiB limit." };
  }

  let destination: URL;
  try {
    destination = await assertPublicHttpsDestination(input.targetUrl, {
      lookupImpl: input.lookupImpl,
    });
  } catch (failure) {
    return {
      ok: false,
      error:
        failure instanceof Error
          ? failure.message
          : "Webhook destination failed validation.",
    };
  }

  const timestamp = input.nowSeconds ?? Math.floor(Date.now() / 1000);
  const signature = signWebhookPayload(
    input.signingSecret,
    input.rawBody,
    timestamp,
  );
  const fetchImpl = input.fetchImpl ?? fetch;

  try {
    const response = await fetchImpl(destination.toString(), {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        "X-ArdaNova-Event": input.eventType,
        "X-ArdaNova-Delivery": input.deliveryId,
        "X-ArdaNova-Signature": signature,
      },
      body: input.rawBody,
      redirect: "error",
      signal: AbortSignal.timeout(WEBHOOK_TIMEOUT_MS),
    });

    if (response.status >= 200 && response.status < 300) {
      return { ok: true, status: response.status };
    }
    return {
      ok: false,
      status: response.status,
      error: `Destination returned HTTP ${response.status}.`,
    };
  } catch {
    return { ok: false, error: "Network delivery failed or timed out." };
  }
}
