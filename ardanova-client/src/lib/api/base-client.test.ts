import { describe, expect, it, vi } from "vitest";

vi.mock("server-only", () => ({}));
vi.mock("~/server/actor-assertion", () => ({
  getActorAssertion: () => null,
  isActorAssertionActive: () => false,
}));

import { BaseApiClient } from "./base-client";

describe("BaseApiClient error messages", () => {
  it("uses the safe error field from a JSON action response", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue(
        new Response(
          JSON.stringify({
            error: "Complete your account setup before funding a project.",
          }),
          { status: 403, headers: { "Content-Type": "application/json" } },
        ),
      ),
    );

    const response = await new BaseApiClient({
      baseUrl: "https://api.example.test",
    }).post("/funding-intents/checkout", {});

    expect(response).toMatchObject({
      status: 403,
      error: "Complete your account setup before funding a project.",
    });
  });

  it("uses Problem Details detail before falling back to raw JSON", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue(
        new Response(
          JSON.stringify({
            title: "Unavailable",
            detail: "Settlement is not available yet.",
          }),
          {
            status: 503,
            headers: { "Content-Type": "application/problem+json" },
          },
        ),
      ),
    );

    const response = await new BaseApiClient({
      baseUrl: "https://api.example.test",
    }).post("/swaps", {});

    expect(response).toMatchObject({
      status: 503,
      error: "Settlement is not available yet.",
    });
  });
});

describe("BaseApiClient correlation id", () => {
  it("sends a fresh correlation id per call and logs only method, status and that id on failure", async () => {
    const fetchMock = vi.fn().mockImplementation(() =>
      Promise.resolve(
        new Response(JSON.stringify({ error: "nope SECRET-BODY" }), {
          status: 500,
        }),
      ),
    );
    vi.stubGlobal("fetch", fetchMock);
    const warn = vi.spyOn(console, "warn").mockImplementation(() => undefined);
    const client = new BaseApiClient({
      baseUrl: "https://api.example.test",
      headers: { "X-Api-Key": "SECRET-KEY" },
    });

    await client.post("/users/person-42/payouts", { note: "SECRET-BODY" });
    await client.get("/users/person-42/payouts");

    const sent = fetchMock.mock.calls.map(([, init]) =>
      new Headers((init as RequestInit).headers).get("X-Correlation-Id"),
    );
    expect(sent[0]).toMatch(/^[A-Za-z0-9._-]{8,64}$/);
    expect(sent[1]).not.toBe(sent[0]);
    const lines = warn.mock.calls.map((call) => String(call[0]));
    expect(lines[0]).toBe(
      `[api] POST failed status=500 correlation=${sent[0]}`,
    );
    expect(lines.join(" ")).not.toMatch(/SECRET|person-42|api\.example\.test/);
    warn.mockRestore();
  });
});
