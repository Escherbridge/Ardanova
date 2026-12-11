import "server-only";

import { decodePushKey } from "~/lib/notifications/web-push";

const RESEND_API_URL = "https://api.resend.com/emails";
const SEND_TIMEOUT_MS = 8000;

export type EnvSource = Readonly<Record<string, string | undefined>>;

export interface NotificationChannelStatus {
  emailConfigured: boolean;
  pushConfigured: boolean;
  pushPublicKey: string | null;
}

export interface ResendEmailMessage {
  to: string;
  subject: string;
  text: string;
  idempotencyKey?: string;
}

export type ResendEmailResult =
  | { sent: true; id: string }
  | {
      sent: false;
      reason: "unconfigured" | "invalid_input" | "provider_error";
      status?: number;
    };

export interface SendResendEmailOptions {
  env?: EnvSource;
  fetchImpl?: typeof fetch;
}

function readTrimmed(envSource: EnvSource, key: string): string | null {
  const value = envSource[key]?.trim();
  return value ? value : null;
}

function hasControlOrLineBreak(value: string): boolean {
  return /[\r\n\u0000-\u001f\u007f]/.test(value);
}

function isValidEmailRecipient(value: string): boolean {
  if (!value || value.length > 320 || hasControlOrLineBreak(value)) {
    return false;
  }
  if (/\s/.test(value)) return false;
  const [local, domain, ...extra] = value.split("@");
  return Boolean(
    extra.length === 0 &&
      local &&
      domain &&
      domain.includes(".") &&
      !domain.startsWith(".") &&
      !domain.endsWith("."),
  );
}

/**
 * Summarizes which external notification delivery channels are configured on
 * the server without exposing private keys or API secrets.
 */
export function getNotificationChannelStatus(
  envSource: EnvSource = process.env,
): NotificationChannelStatus {
  const resendApiKey = readTrimmed(envSource, "RESEND_API_KEY");
  const resendFrom = readTrimmed(envSource, "RESEND_FROM");
  const emailConfigured = Boolean(
    resendApiKey && resendFrom && !hasControlOrLineBreak(resendFrom),
  );

  const publicKey = readTrimmed(envSource, "WEB_PUSH_VAPID_PUBLIC_KEY");
  const privateKey = readTrimmed(envSource, "WEB_PUSH_VAPID_PRIVATE_KEY");
  const subject = readTrimmed(envSource, "WEB_PUSH_VAPID_SUBJECT");

  let pushConfigured = false;
  let validatedPublicKey: string | null = null;
  if (
    publicKey &&
    privateKey &&
    subject &&
    !hasControlOrLineBreak(subject) &&
    (subject.startsWith("mailto:") || subject.startsWith("https://"))
  ) {
    try {
      decodePushKey(publicKey);
      const trimmedPriv = privateKey.trim();
      if (/^[A-Za-z0-9_-]+={0,2}$/.test(trimmedPriv)) {
        const normalizedPriv =
          trimmedPriv.replace(/-/g, "+").replace(/_/g, "/") +
          "=".repeat((4 - (trimmedPriv.length % 4)) % 4);
        if (Buffer.from(normalizedPriv, "base64").length === 32) {
          pushConfigured = true;
          validatedPublicKey = publicKey;
        }
      }
    } catch {
      pushConfigured = false;
    }
  }

  return {
    emailConfigured,
    pushConfigured,
    pushPublicKey: validatedPublicKey,
  };
}

/**
 * Sends a plain-text transactional email via Resend.
 * Safely no-ops when RESEND_API_KEY / RESEND_FROM are unconfigured and never
 * echoes credentials, recipient addresses, or raw provider error bodies.
 */
export async function sendResendEmail(
  message: ResendEmailMessage,
  options: SendResendEmailOptions = {},
): Promise<ResendEmailResult> {
  const envSource = options.env ?? process.env;
  const fetchImpl = options.fetchImpl ?? fetch;

  const to = message.to.trim();
  const subject = message.subject.trim();
  const text = message.text.trim();

  if (
    !isValidEmailRecipient(to) ||
    !subject ||
    subject.length > 200 ||
    hasControlOrLineBreak(subject) ||
    !text
  ) {
    return { sent: false, reason: "invalid_input" };
  }

  const apiKey = readTrimmed(envSource, "RESEND_API_KEY");
  const from = readTrimmed(envSource, "RESEND_FROM");
  if (!apiKey || !from || hasControlOrLineBreak(from)) {
    return { sent: false, reason: "unconfigured" };
  }

  const idempotencyKey = message.idempotencyKey?.trim();
  if (idempotencyKey !== undefined && hasControlOrLineBreak(idempotencyKey)) {
    return { sent: false, reason: "invalid_input" };
  }

  const headers: Record<string, string> = {
    Authorization: `Bearer ${apiKey}`,
    "Content-Type": "application/json",
  };
  if (idempotencyKey) {
    headers["Idempotency-Key"] = idempotencyKey;
  }

  try {
    const response = await fetchImpl(RESEND_API_URL, {
      method: "POST",
      headers,
      body: JSON.stringify({
        from,
        to: [to],
        subject,
        text,
      }),
      redirect: "error",
      signal: AbortSignal.timeout(SEND_TIMEOUT_MS),
    });

    if (!response.ok) {
      return {
        sent: false,
        reason: "provider_error",
        status: response.status,
      };
    }

    const data = (await response.json().catch(() => null)) as {
      id?: unknown;
    } | null;
    return {
      sent: true,
      id: typeof data?.id === "string" && data.id ? data.id : "accepted",
    };
  } catch {
    return { sent: false, reason: "provider_error" };
  }
}
