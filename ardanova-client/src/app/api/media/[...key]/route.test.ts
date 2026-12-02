import { afterEach, describe, expect, it, vi } from "vitest";

vi.mock("~/env", () => ({
  env: { API_URL: "http://backend.test", API_KEY: "service-key" },
}));

import { resetMediaRateLimit } from "~/lib/media-rate-limit";

import { GET } from "./route";

/** Headers of the first backend call, read through a typed seam. */
function sentHeaders(fetchMock: ReturnType<typeof vi.fn>): Headers {
  const init = (fetchMock.mock.calls as unknown[][])[0]?.[1] as
    | RequestInit
    | undefined;
  return new Headers(init?.headers);
}

function request(...key: string[]) {
  return requestFrom("203.0.113.1", ...key);
}

function requestFrom(ip: string, ...key: string[]) {
  return GET(
    new Request("http://client.test/api/media", {
      headers: { "x-real-ip": ip },
    }),
    {
      params: Promise.resolve({ key }),
    },
  );
}

describe("GET /api/media/[...key]", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    resetMediaRateLimit();
  });

  it("relays the backend's signed redirect for a stored key", async () => {
    const fetchMock = vi.fn().mockResolvedValue(
      new Response(null, {
        status: 302,
        headers: { Location: "https://bucket.test/k?X-Amz-Signature=abc" },
      }),
    );
    vi.stubGlobal("fetch", fetchMock);

    const response = await request(
      "projects",
      "user_abc",
      "20261202",
      "photo_1a2b3c4d.png",
    );

    expect(response.status).toBe(302);
    expect(response.headers.get("location")).toBe(
      "https://bucket.test/k?X-Amz-Signature=abc",
    );
    expect(fetchMock).toHaveBeenCalledWith(
      "http://backend.test/api/media/projects/user_abc/20261202/photo_1a2b3c4d.png",
      expect.objectContaining({
        headers: {
          "X-Api-Key": "service-key",
          "X-Forwarded-Client-Ip": "203.0.113.1",
        },
        redirect: "manual",
      }),
    );
  });

  it("refuses dot segments without calling the backend", async () => {
    const fetchMock = vi.fn();
    vi.stubGlobal("fetch", fetchMock);

    const response = await request("projects", "..", "attachments");

    expect(response.status).toBe(400);
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("answers 404 when the backend will not serve the key", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue(new Response("{}", { status: 404 })),
    );

    expect((await request("projects", "x")).status).toBe(404);
  });

  it("429s one IP past its budget without affecting another", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue(new Response("{}", { status: 404 })),
    );

    for (let count = 0; count < 600; count += 1) {
      await requestFrom("203.0.113.50", "projects", "x");
    }

    expect((await requestFrom("203.0.113.50", "projects", "x")).status).toBe(
      429,
    );
    expect((await requestFrom("198.51.100.4", "projects", "x")).status).toBe(
      404,
    );
  });

  it("partitions on X-Real-IP and ignores a spoofed X-Forwarded-For", async () => {
    const fetchMock = vi
      .fn()
      .mockResolvedValue(new Response("{}", { status: 404 }));
    vi.stubGlobal("fetch", fetchMock);

    await GET(
      new Request("http://client.test/api/media", {
        headers: {
          "x-forwarded-for": "6.6.6.6, 1.2.3.4",
          "x-real-ip": "203.0.113.9",
        },
      }),
      { params: Promise.resolve({ key: ["projects", "x"] }) },
    );

    expect(sentHeaders(fetchMock).get("X-Forwarded-Client-Ip")).toBe(
      "203.0.113.9",
    );
  });

  it("forwards no IP when X-Real-IP is not an address", async () => {
    const fetchMock = vi
      .fn()
      .mockResolvedValue(new Response("{}", { status: 404 }));
    vi.stubGlobal("fetch", fetchMock);

    await requestFrom("not-an-ip", "projects", "x");

    expect(sentHeaders(fetchMock).has("X-Forwarded-Client-Ip")).toBe(false);
  });
});
