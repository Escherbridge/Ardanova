import crypto from "node:crypto";

import { describe, expect, it, vi } from "vitest";

vi.mock("server-only", () => ({}));

import { assertPublicHttpsDestination } from "./ssrf-guard";
import {
  MAX_WEBHOOK_PAYLOAD_BYTES,
  decryptWebhookSecret,
  deliverWebhookRequest,
  encryptWebhookSecret,
  signWebhookPayload,
} from "./webhook-dispatcher";

const TEST_MASTER = "0123456789abcdef0123456789abcdef";

describe("webhook-dispatcher", () => {
  it("matches deterministic HKDF + AES-256-GCM + AAD vector for .NET cross-language parity", () => {
    const fixedIv = Buffer.from("00112233445566778899aabb", "hex");
    const ownerUserId = "user_1";
    const scopeId = "user_1";
    const secret = "whsec_test_vector_secret_1234567890";

    const envelope = encryptWebhookSecret(secret, ownerUserId, scopeId, {
      secretMaterial: TEST_MASTER,
      iv: fixedIv,
    });

    // Compute independent reference ciphertext/tag with raw HKDF + AES-256-GCM
    const derivedKey = Buffer.from(
      crypto.hkdfSync(
        "sha256",
        Buffer.from(TEST_MASTER, "utf8"),
        Buffer.from("ardanova-webhook-secret-v1", "utf8"),
        Buffer.from("aes-256-gcm", "utf8"),
        32,
      ),
    );
    const cipher = crypto.createCipheriv("aes-256-gcm", derivedKey, fixedIv);
    cipher.setAAD(Buffer.from(`${ownerUserId}:${scopeId}`, "utf8"));
    const ct = Buffer.concat([cipher.update(secret, "utf8"), cipher.final()]);
    const tag = cipher.getAuthTag();
    const expected = `v1.${fixedIv.toString("base64url")}.${ct.toString("base64url")}.${tag.toString("base64url")}`;

    expect(envelope).toBe(expected);
    expect(
      decryptWebhookSecret(envelope, ownerUserId, scopeId, {
        secretMaterial: TEST_MASTER,
      }),
    ).toBe(secret);

    expect(() =>
      decryptWebhookSecret(envelope, "user_2", scopeId, {
        secretMaterial: TEST_MASTER,
      }),
    ).toThrow();
    expect(() =>
      decryptWebhookSecret(envelope, ownerUserId, scopeId, {
        secretMaterial: "fedcba9876543210fedcba9876543210",
      }),
    ).toThrow();
  });

  it("falls back to AUTH_SECRET when WEBHOOK_SECRET_KEY is empty string", () => {
    const prevKey = process.env.WEBHOOK_SECRET_KEY;
    const prevAuth = process.env.AUTH_SECRET;
    process.env.WEBHOOK_SECRET_KEY = "";
    process.env.AUTH_SECRET = TEST_MASTER;
    try {
      const enc = encryptWebhookSecret("whsec_empty_env", "u1", "u1");
      expect(decryptWebhookSecret(enc, "u1", "u1")).toBe("whsec_empty_env");
    } finally {
      if (prevKey === undefined) delete process.env.WEBHOOK_SECRET_KEY;
      else process.env.WEBHOOK_SECRET_KEY = prevKey;
      if (prevAuth === undefined) delete process.env.AUTH_SECRET;
      else process.env.AUTH_SECRET = prevAuth;
    }
  });

  it("signs webhook payloads deterministically with X-ArdaNova-Signature format", () => {
    const sig = signWebhookPayload(
      "whsec_abc",
      '{"id":"evt_1","type":"webhook.test"}',
      1_700_000_000,
    );
    const expectedDigest = crypto
      .createHmac("sha256", "whsec_abc")
      .update('1700000000.{"id":"evt_1","type":"webhook.test"}')
      .digest("hex");

    expect(sig).toBe(`t=1700000000,v1=${expectedDigest}`);
  });

  it("blocks non-HTTPS, credentials, private IPv4/IPv6/CGNAT, and non-public DNS answers", async () => {
    const badUrls = [
      "http://hooks.example.com/hook",
      "https://user:pass@hooks.example.com/hook",
      "https://hooks.example.com/hook#frag",
      "https://localhost/hook",
      "https://127.0.0.1/hook",
      "https://10.0.0.5/hook",
      "https://100.64.0.1/hook",
      "https://169.254.169.254/latest/meta-data",
      "https://[::1]/hook",
      "https://[fc00::1]/hook",
      "https://[fe80::1]/hook",
    ];
    for (const url of badUrls) {
      await expect(assertPublicHttpsDestination(url)).rejects.toThrow();
    }

    await expect(
      assertPublicHttpsDestination("https://rebind.example.com/hook", {
        lookupImpl: vi
          .fn()
          .mockResolvedValue([{ address: "192.168.1.10", family: 4 }]),
      }),
    ).rejects.toThrow(/non-public/i);
  });

  it("delivers signed webhook POST with redirect=error and enforces payload size cap", async () => {
    const oversized = "x".repeat(MAX_WEBHOOK_PAYLOAD_BYTES + 1);
    const tooBig = await deliverWebhookRequest({
      targetUrl: "https://hooks.example.com/hook",
      signingSecret: "whsec_abc",
      eventType: "webhook.test",
      eventId: "evt_1",
      deliveryId: "del_1",
      rawBody: oversized,
    });
    expect(tooBig).toEqual({
      ok: false,
      error: "Webhook payload exceeds 256 KiB limit.",
    });

    const fetchImpl = vi
      .fn<typeof fetch>()
      .mockResolvedValue(new Response(null, { status: 204 }));
    const lookupImpl = vi
      .fn()
      .mockResolvedValue([{ address: "93.184.216.34", family: 4 }]);

    const rawBody = '{"id":"evt_1","type":"webhook.test"}';
    const result = await deliverWebhookRequest({
      targetUrl: "https://hooks.example.com/hook",
      signingSecret: "whsec_abc",
      eventType: "webhook.test",
      eventId: "evt_1",
      deliveryId: "del_1",
      rawBody,
      fetchImpl,
      lookupImpl,
      nowSeconds: 1_700_000_000,
    });

    expect(result).toEqual({ ok: true, status: 204 });
    const firstCall = fetchImpl.mock.calls[0];
    const [url, init] = firstCall ?? [];
    expect(url).toBe("https://hooks.example.com/hook");
    expect(init?.redirect).toBe("error");
    expect(init?.headers).toMatchObject({
      "Content-Type": "application/json",
      "X-ArdaNova-Event": "webhook.test",
      "X-ArdaNova-Delivery": "del_1",
      "X-ArdaNova-Signature": signWebhookPayload(
        "whsec_abc",
        rawBody,
        1_700_000_000,
      ),
    });
  });
});
