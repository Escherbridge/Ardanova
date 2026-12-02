import { z } from "zod";
import { TRPCError } from "@trpc/server";
import { createTRPCRouter, protectedProcedure } from "~/server/api/trpc";
import { apiClient } from "~/lib/api";
import {
  MEDIA_UPLOAD_RULES,
  mediaFileProblem,
  mediaUploadPurposeSchema,
} from "~/lib/contracts/media-upload";
import { PROJECT_MEDIA_MAX_FILES } from "~/lib/contracts/project-create-contract";

/**
 * Every presigned upload passes this shape. The caller names a PURPOSE, never a folder: the
 * server maps it to the storage folder and enforces that purpose's type allow-list and size
 * cap (MEDIA_UPLOAD_RULES), so a document cannot be filed under a public prefix by asking for
 * one. Applies to the single and bulk entry points alike.
 */
const uploadFileSchema = z
  .object({
    fileName: z.string().min(1).max(256),
    contentType: z.string().min(1).max(128),
    fileSize: z.number().int().positive(),
    purpose: mediaUploadPurposeSchema,
  })
  .strict()
  .superRefine((file, context) => {
    const problem = mediaFileProblem(file.purpose, {
      name: file.fileName,
      type: file.contentType,
      size: file.fileSize,
    });
    if (problem) context.addIssue({ code: "custom", message: problem });
  });

/**
 * Maps a refused presign onto a tRPC error with a message a person can read. Storage not set
 * up (409) or failing (5xx) is SERVICE_UNAVAILABLE with a fixed sentence, never the API's
 * generic "An error occurred"; a validation refusal keeps the API's own reason.
 */
const STORAGE_UNAVAILABLE_MESSAGE = "Photo upload isn't available right now.";

export function uploadUrlFailure(response: {
  status?: number;
  error?: string | null;
}): TRPCError {
  const status = response.status ?? 500;
  if (status === 400 || status === 422) {
    return new TRPCError({
      code: "BAD_REQUEST",
      message: response.error ?? "That file can't be uploaded.",
    });
  }
  return new TRPCError({
    code: "SERVICE_UNAVAILABLE",
    message: STORAGE_UNAVAILABLE_MESSAGE,
  });
}

export const attachmentRouter = createTRPCRouter({
  getUploadUrl: protectedProcedure
    .input(uploadFileSchema)
    .mutation(async ({ input, ctx }) => {
      const userId = ctx.session.user.id;
      const response = await apiClient.attachments.getUploadUrl(userId, {
        fileName: input.fileName,
        contentType: input.contentType,
        fileSize: input.fileSize,
        folder: MEDIA_UPLOAD_RULES[input.purpose].folder,
      });
      if (response.error || !response.data) {
        throw uploadUrlFailure(response);
      }
      return response.data;
    }),

  getUploadUrls: protectedProcedure
    .input(
      z
        .object({
          files: z.array(uploadFileSchema).min(1).max(PROJECT_MEDIA_MAX_FILES),
        })
        .strict(),
    )
    .mutation(async ({ input, ctx }) => {
      const userId = ctx.session.user.id;
      const files = input.files.map((file) => ({
        fileName: file.fileName,
        contentType: file.contentType,
        fileSize: file.fileSize,
        folder: MEDIA_UPLOAD_RULES[file.purpose].folder,
      }));
      const response = await apiClient.attachments.getUploadUrls(userId, {
        files,
      });
      if (response.error || !response.data) {
        throw uploadUrlFailure(response);
      }
      return response.data;
    }),

  getDownloadUrl: protectedProcedure
    .input(
      z.object({
        id: z.string(),
        expirationMinutes: z
          .number()
          .min(1)
          .max(24 * 60)
          .optional(),
      }),
    )
    .query(async ({ input }) => {
      const response = await apiClient.attachments.getDownloadUrl(
        input.id,
        input.expirationMinutes ?? 60,
      );
      if (response.error || !response.data) {
        throw new TRPCError({
          code: "INTERNAL_SERVER_ERROR",
          message: response.error ?? "Failed to get download URL",
        });
      }
      return response.data;
    }),

  getPublicUrl: protectedProcedure
    .input(z.object({ id: z.string() }))
    .query(async ({ input }) => {
      const response = await apiClient.attachments.getPublicUrl(input.id);
      if (response.error || !response.data) {
        throw new TRPCError({
          code: "INTERNAL_SERVER_ERROR",
          message: response.error ?? "Failed to get public URL",
        });
      }
      return response.data;
    }),

  // The uploader is the authenticated caller. A caller-supplied owner is not accepted,
  // so an attachment can never be attributed to someone else's account.
  create: protectedProcedure
    .input(
      z
        .object({
          bucketPath: z.string().min(1).max(1_024),
          type: z.string().min(1).max(128),
          fileName: z.string().max(256).optional(),
          fileSize: z.number().int().positive().optional(),
        })
        .strict(),
    )
    .mutation(async ({ input, ctx }) => {
      const userId = ctx.session.user.id;
      const response = await apiClient.attachments.create({
        uploadedById: userId,
        bucketPath: input.bucketPath,
        type: input.type,
        fileName: input.fileName,
        fileSize: input.fileSize,
      });
      if (response.error || !response.data) {
        throw new TRPCError({
          code: "INTERNAL_SERVER_ERROR",
          message: response.error ?? "Failed to create attachment",
        });
      }
      return response.data;
    }),

  delete: protectedProcedure
    .input(z.object({ id: z.string() }))
    .mutation(async ({ input }) => {
      const response = await apiClient.attachments.delete(input.id);
      if (response.error) {
        throw new TRPCError({
          code: "INTERNAL_SERVER_ERROR",
          message: response.error,
        });
      }
      return { success: true };
    }),
});
