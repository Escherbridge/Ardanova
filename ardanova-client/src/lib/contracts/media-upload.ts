import { z } from "zod";

import {
  PROJECT_MEDIA_CONTENT_TYPES,
  PROJECT_MEDIA_IMAGE_TYPES,
  PROJECT_MEDIA_MAX_FILE_BYTES,
  PROJECT_MEDIA_MAX_FILES,
} from "./project-create-contract";

/**
 * Why a file is being uploaded. The server derives the storage folder from this, so a caller
 * can never file a private file under a public prefix (see `attachment.getUploadUrl`).
 */
export const MEDIA_UPLOAD_PURPOSES = [
  "post",
  "avatar",
  "project",
  "attachment",
] as const;
export const mediaUploadPurposeSchema = z.enum(MEDIA_UPLOAD_PURPOSES);
export type MediaUploadPurpose = z.infer<typeof mediaUploadPurposeSchema>;

export interface MediaUploadRules {
  /** Storage folder; the public ones mirror MediaKeyPolicy.PublicFolders on the backend. */
  folder: "posts" | "avatars" | "projects" | "attachments";
  contentTypes: readonly string[];
  maxFileBytes: number;
  maxFiles: number;
}

const AVATAR_TYPES = ["image/png", "image/jpeg", "image/webp"] as const;

/** One table, read by the picker (client) and by `attachment.getUploadUrl(s)` (server). */
export const MEDIA_UPLOAD_RULES: Record<MediaUploadPurpose, MediaUploadRules> =
  {
    post: {
      folder: "posts",
      contentTypes: PROJECT_MEDIA_IMAGE_TYPES,
      maxFileBytes: 10_000_000,
      maxFiles: 6,
    },
    avatar: {
      folder: "avatars",
      contentTypes: AVATAR_TYPES,
      maxFileBytes: 5_000_000,
      maxFiles: 1,
    },
    project: {
      folder: "projects",
      contentTypes: PROJECT_MEDIA_CONTENT_TYPES,
      maxFileBytes: PROJECT_MEDIA_MAX_FILE_BYTES,
      maxFiles: PROJECT_MEDIA_MAX_FILES,
    },
    attachment: {
      folder: "attachments",
      contentTypes: PROJECT_MEDIA_CONTENT_TYPES,
      maxFileBytes: PROJECT_MEDIA_MAX_FILE_BYTES,
      maxFiles: PROJECT_MEDIA_MAX_FILES,
    },
  };

/** Why `file` may not be uploaded for `purpose`, or null when it may. */
export function mediaFileProblem(
  purpose: MediaUploadPurpose,
  file: { name: string; type: string; size: number },
): string | null {
  const rules = MEDIA_UPLOAD_RULES[purpose];
  if (!rules.contentTypes.includes(file.type.trim().toLowerCase()))
    return `${file.name}: this file type is not supported here.`;
  if (file.size > rules.maxFileBytes)
    return `${file.name}: files must be ${Math.floor(rules.maxFileBytes / 1_000_000)}MB or smaller.`;
  return null;
}

/** The accept attribute for a file input of this purpose. */
export function mediaAcceptAttribute(purpose: MediaUploadPurpose): string {
  return MEDIA_UPLOAD_RULES[purpose].contentTypes.join(",");
}

/** The same-origin read path for a stored key; `/api/media` 302s to a signed GET for public folders only. */
export function mediaUrl(bucketPath: string): string {
  return `/api/media/${bucketPath.split("/").map(encodeURIComponent).join("/")}`;
}

/** One image on a post: what the composer sends and the feed card returns. */
export const POST_MEDIA_MAX_ITEMS = MEDIA_UPLOAD_RULES.post.maxFiles;
export const postMediaItemSchema = z
  .object({
    bucketPath: z.string().min(1).max(512),
    alt: z.string().max(200).optional(),
  })
  .strict();
export type PostMediaItem = z.infer<typeof postMediaItemSchema>;

/** Mirrors UserStoragePrefix.SegmentFor on the backend: the owner segment every key an actor uploads carries. */
export function userStorageSegment(userId: string): string | null {
  const sanitized = Array.from(userId.trim(), (character) =>
    /^[A-Za-z0-9_-]$/.test(character) ? character : "-",
  )
    .join("")
    .replace(/^-+|-+$/g, "");
  return sanitized ? `user_${sanitized}` : null;
}

/** True when `bucketPath` sits directly under `purpose`'s folder, stamped with this user's own owner segment. */
export function isOwnUpload(
  bucketPath: string,
  purpose: MediaUploadPurpose,
  userId: string,
): boolean {
  const segment = userStorageSegment(userId);
  const segments = bucketPath.split("/");
  return (
    segment !== null &&
    segments.length === 4 &&
    segments[0] === MEDIA_UPLOAD_RULES[purpose].folder &&
    segments[1] === segment &&
    segments.every((part) => part !== "" && part !== "." && part !== "..")
  );
}
