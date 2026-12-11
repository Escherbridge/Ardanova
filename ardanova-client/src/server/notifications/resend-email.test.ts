import { describe, expect, it, vi } from "vitest";

vi.mock("server-only", () => ({}));

import { getNotificationChannelStatus, sendResendEmail } from "./resend-email";

function validPublicKey(): string {
  const raw = new Uint8Array(65);
  raw[0] = 0x04;
  return Buffer.from(raw)
    .toString("base64")
    .replace(/\+/g, "-")
    .replace(/\//g, "_")
    .replace(/=+$/, "");
}

function validPrivateKey(): string {
  return Buffer.alloc(32, 7).toString("base64url");
}

describe("getNotificationChannelStatus", () => {
  it("reports unconfigured when secrets are missing and never exposes private keys", () => {
    const status = getNotificationChannelStatus({});
    expect(status).toEqual({
      emailConfigured: false,
      pushConfigured: false,
      pushPublicKey: null,
    });
  });

  it("requires valid 65-byte VAPID public key, 32-byte private key, and subject", () => {
    const pub = validPublicKey();
    const priv = validPrivateKey();
    const configured = getNotificationChannelStatus({
      RESEND_API_KEY: "re_test_dummy",
      RESEND_FROM: "ArdaNova <no-reply@example.com>",
      WEB_PUSH_VAPID_PUBLIC_KEY: pub,
      WEB_PUSH_VAPID_PRIVATE_KEY: priv,
      WEB_PUSH_VAPID_SUBJECT: "mailto:support@example.com",
    });

    expect(configured).toEqual({
      emailConfigured: true,
      pushConfigured: true,
      pushPublicKey: pub,
    });
    expect(JSON.stringify(configured)).not.toContain("re_test_dummy");
    expect(JSON.stringify(configured)).not.toContain(priv);

    const badPriv = getNotificationChannelStatus({
      WEB_PUSH_VAPID_PUBLIC_KEY: pub,
      WEB_PUSH_VAPID_PRIVATE_KEY: "priv_dummy",
      WEB_PUSH_VAPID_SUBJECT: "mailto:support@example.com",
    });
    expect(badPriv.pushConfigured).toBe(false);
    expect(badPriv.pushPublicKey).toBeNull();

    const badPub = getNotificationChannelStatus({
      WEB_PUSH_VAPID_PUBLIC_KEY: "invalid-key",
      WEB_PUSH_VAPID_PRIVATE_KEY: priv,
      WEB_PUSH_VAPID_SUBJECT: "mailto:support@example.com",
    });
    expect(badPub.pushConfigured).toBe(false);
    expect(badPub.pushPublicKey).toBeNull();
  });
});

describe("sendResendEmail", () => {
  it("returns unconfigured cleanly without making network calls when keys are absent", async () => {
    const fetchMock = vi.fn();
    const result = await sendResendEmail(
      {
        to: "member@example.com",
        subject: "Update available",
        text: "Check your dashboard.",
      },
      { env: {}, fetchImpl: fetchMock as unknown as typeof fetch },
    );

    expect(result).toEqual({ sent: false, reason: "unconfigured" });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("rejects header injection / CRLF in recipient and subject before env lookup", async () => {
    const fetchMock = vi.fn();
    const env = {
      RESEND_API_KEY: "re_test_dummy",
      RESEND_FROM: "ArdaNova <no-reply@example.com>",
    };

    const badSubject = await sendResendEmail(
      {
        to: "member@example.com",
        subject: "Hello\r\nBcc: attacker@evil.com",
        text: "Body",
      },
      { env, fetchImpl: fetchMock as unknown as typeof fetch },
    );
    expect(badSubject).toEqual({ sent: false, reason: "invalid_input" });

    const badRecipient = await sendResendEmail(
      {
        to: "member@example.com\nX-Test: 1",
        subject: "Hello",
        text: "Body",
      },
      { env, fetchImpl: fetchMock as unknown as typeof fetch },
    );
    expect(badRecipient).toEqual({ sent: false, reason: "invalid_input" });

    const badIdempotency = await sendResendEmail(
      {
        to: "member@example.com",
        subject: "Hello",
        text: "Body",
        idempotencyKey: "key\r\nX-Test: 1",
      },
      { env, fetchImpl: fetchMock as unknown as typeof fetch },
    );
    expect(badIdempotency).toEqual({ sent: false, reason: "invalid_input" });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("sends with Bearer auth, Idempotency-Key, and redirect: error on success", async () => {
    const fetchMock = vi.fn<typeof fetch>().mockResolvedValue(
      new Response(JSON.stringify({ id: "email_123" }), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      }),
    );

    const result = await sendResendEmail(
      {
        to: "member@example.com",
        subject: "Milestone approved",
        text: "Your milestone has been approved.",
        idempotencyKey: "milestone-123",
      },
      {
        env: {
          RESEND_API_KEY: "re_test_dummy",
          RESEND_FROM: "ArdaNova <no-reply@example.com>",
        },
        fetchImpl: fetchMock,
      },
    );

    expect(result).toEqual({ sent: true, id: "email_123" });
    expect(fetchMock).toHaveBeenCalledTimes(1);
    const call = fetchMock.mock.calls[0];
    if (!call) throw new Error("Expected fetch to be called");
    const [url, init] = call;
    expect(url).toBe("https://api.resend.com/emails");
    expect(init?.method).toBe("POST");
    expect(init?.redirect).toBe("error");
    expect(init?.headers).toMatchObject({
      Authorization: "Bearer re_test_dummy",
      "Content-Type": "application/json",
      "Idempotency-Key": "milestone-123",
    });
  });

  it("redacts non-2xx provider error bodies and network exceptions", async () => {
    const errorFetch = vi.fn().mockResolvedValue(
      new Response("Secret upstream provider stacktrace", {
        status: 422,
      }),
    );

    const httpFail = await sendResendEmail(
      {
        to: "member@example.com",
        subject: "Hello",
        text: "Body",
      },
      {
        env: {
          RESEND_API_KEY: "re_test_dummy",
          RESEND_FROM: "ArdaNova <no-reply@example.com>",
        },
        fetchImpl: errorFetch as unknown as typeof fetch,
      },
    );

    expect(httpFail).toEqual({
      sent: false,
      reason: "provider_error",
      status: 422,
    });
    expect(JSON.stringify(httpFail)).not.toContain("Secret upstream");

    const throwFetch = vi
      .fn()
      .mockRejectedValue(new Error("re_test_dummy network socket leaked"));

    const netFail = await sendResendEmail(
      {
        to: "member@example.com",
        subject: "Hello",
        text: "Body",
      },
      {
        env: {
          RESEND_API_KEY: "re_test_dummy",
          RESEND_FROM: "ArdaNova <no-reply@example.com>",
        },
        fetchImpl: throwFetch as unknown as typeof fetch,
      },
    );

    expect(netFail).toEqual({ sent: false, reason: "provider_error" });
    expect(JSON.stringify(netFail)).not.toContain("re_test_dummy");
  });
});
