import { describe, expect, it } from "vitest";

import { uploadFolderSchema } from "./upload-folders";

describe("uploadFolderSchema", () => {
  it.each(["projects", "posts", "avatars", "attachments"])(
    "accepts %s",
    (folder) => {
      expect(uploadFolderSchema.safeParse(folder).success).toBe(true);
    },
  );

  it.each(["kyc", "receipts", "projects/../kyc", "projects/secret", ""])(
    "rejects %j so private files cannot be filed under a public prefix",
    (folder) => {
      expect(uploadFolderSchema.safeParse(folder).success).toBe(false);
    },
  );
});
