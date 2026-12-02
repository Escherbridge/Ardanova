import { afterAll, afterEach, describe, expect, it, vi } from "vitest";

import {
  browserOverTheBff,
  dotNetAnswer,
  dotNetBaseUrl,
  fakeDotNetApi,
  refusalOf,
} from "~/server/api/dotnet-test-edge";

vi.mock("server-only", () => ({}));
vi.mock("~/server/auth", () => ({
  auth: async () => ({
    expires: "2099-01-01T00:00:00Z",
    user: { id: "member-ada", role: "INDIVIDUAL" },
  }),
}));

const browser = await browserOverTheBff();

afterEach(() => vi.unstubAllGlobals());
afterAll(() => vi.unstubAllEnvs());

const issued = {
  uploadUrl: "https://bucket.example/put",
  bucketPath: "posts/user_member-ada/20261202/barn.png",
  publicUrl:
    "https://app.example/api/media/posts/user_member-ada/20261202/barn.png",
  expiresAt: "2026-12-02T10:00:00Z",
};
const png = {
  fileName: "barn.png",
  contentType: "image/png",
  fileSize: 2_000_000,
};

describe("attachment.getUploadUrl: the server picks the folder from the purpose", () => {
  it.each([
    ["post", "posts"],
    ["avatar", "avatars"],
    ["project", "projects"],
    ["attachment", "attachments"],
  ] as const)("files a %s upload under %s", async (purpose, folder) => {
    const requests = fakeDotNetApi(() => dotNetAnswer(200, issued));
    await browser.attachment.getUploadUrl.mutate({ ...png, purpose });
    expect(requests[0]?.url).toBe(
      `${dotNetBaseUrl}/api/attachments/upload-url`,
    );
    expect(requests[0]?.body).toMatchObject({ folder });
  });

  it("refuses a document for a public-folder purpose before the API is asked", async () => {
    const requests = fakeDotNetApi(() => dotNetAnswer(200, issued));
    await refusalOf(
      browser.attachment.getUploadUrl.mutate({
        fileName: "plan.pdf",
        contentType: "application/pdf",
        fileSize: 1_000,
        purpose: "post",
      }),
    );
    expect(requests).toEqual([]);
  });

  it("refuses an oversized avatar and a caller-chosen folder", async () => {
    const requests = fakeDotNetApi(() => dotNetAnswer(200, issued));
    await refusalOf(
      browser.attachment.getUploadUrl.mutate({
        ...png,
        fileSize: 6_000_000,
        purpose: "avatar",
      }),
    );
    await refusalOf(
      browser.attachment.getUploadUrl.mutate({
        ...png,
        purpose: "post",
        folder: "attachments",
      } as never),
    );
    expect(requests).toEqual([]);
  });

  it("answers storage that is not set up with one fixed sentence, not the API generic error", async () => {
    fakeDotNetApi(() =>
      dotNetAnswer(409, {
        error: "File uploads are not set up on this server yet.",
      }),
    );
    const refusal = await refusalOf(
      browser.attachment.getUploadUrl.mutate({ ...png, purpose: "post" }),
    );
    expect(refusal.data?.code).toBe("SERVICE_UNAVAILABLE");
    expect(refusal.message).toBe("Photo upload isn't available right now.");

    fakeDotNetApi(() =>
      dotNetAnswer(500, {
        error: "An error occurred processing your request.",
      }),
    );
    const failure = await refusalOf(
      browser.attachment.getUploadUrl.mutate({ ...png, purpose: "post" }),
    );
    expect(failure.message).toBe("Photo upload isn't available right now.");
  });
});

describe("profile.updateAvatar", () => {
  it("points the profile at the caller's own avatars/ key as an absolute /api/media URL", async () => {
    const requests = fakeDotNetApi(() =>
      dotNetAnswer(200, { id: "member-ada", name: "Ada" }),
    );
    await browser.profile.updateAvatar.mutate({
      bucketPath: "avatars/user_member-ada/20261202/me.png",
    });
    expect(requests[0]?.method).toBe("PUT");
    const { image } = requests[0]?.body as { image: string };
    expect(image).toMatch(
      /^https?:\/\/[^/]+\/api\/media\/avatars\/user_member-ada\/20261202\/me\.png$/,
    );
  });

  it.each([
    "avatars/user_member-bob/20261202/me.png",
    "posts/user_member-ada/20261202/me.png",
    "attachments/user_member-ada/20261202/id.pdf",
    "avatars/user_member-ada/20261202/../x.png",
  ])("refuses %s without touching the profile", async (bucketPath) => {
    const requests = fakeDotNetApi(() => dotNetAnswer(200, {}));
    await refusalOf(browser.profile.updateAvatar.mutate({ bucketPath }));
    expect(requests).toEqual([]);
  });
});
