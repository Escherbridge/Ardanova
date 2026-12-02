import { z } from "zod";
import { TRPCError } from "@trpc/server";
import {
  createTRPCRouter,
  protectedProcedure,
  publicProcedure,
} from "~/server/api/trpc";
import { apiClient } from "~/lib/api";
import {
  skillMemberMatchListSchema,
  skillNodeListSchema,
  skillNodeSchema,
} from "~/lib/contracts/skill-contract";

function invalidSkillContract(): TRPCError {
  return new TRPCError({
    code: "BAD_GATEWAY",
    message: "Skill response did not match the skill API contract",
  });
}

const slugSchema = z.string().min(1).max(100);

export const skillRouter = createTRPCRouter({
  // Type-ahead across every tier (`q`), a node's children (`parent`), or with neither the categories.
  // The tree is vocabulary, so like taxonomy it is readable signed out.
  search: publicProcedure
    .input(
      z
        .object({
          q: z.string().max(100).optional(),
          parent: slugSchema.optional(),
          limit: z.number().int().min(1).max(100).optional(),
        })
        .optional(),
    )
    .query(async ({ input }) => {
      const response = await apiClient.skills.search(input ?? {});
      if (response.error || !response.data) {
        throw new Error(response.error ?? "Failed to fetch skills");
      }
      const result = skillNodeListSchema.safeParse(response.data);
      if (!result.success) throw invalidSkillContract();
      return result.data;
    }),

  // "Add 'text' as a new skill": returns the existing node when the text already is one.
  addCustom: protectedProcedure
    .input(
      z.object({
        label: z.string().trim().min(1).max(100),
        parentSlug: slugSchema.optional(),
      }),
    )
    .mutation(async ({ input }) => {
      const response = await apiClient.skills.addCustom(input);
      if (response.error || !response.data) {
        throw new TRPCError({
          code: "BAD_REQUEST",
          message: response.error ?? "Failed to add the skill",
        });
      }
      const result = skillNodeSchema.safeParse(response.data);
      if (!result.success) throw invalidSkillContract();
      return result.data;
    }),

  // Members who hold the asked-for skills (a specialty reaches the skills beneath it).
  matchingMembers: protectedProcedure
    .input(
      z.object({
        slugs: z.array(slugSchema).min(1).max(20),
        limit: z.number().int().min(1).max(100).optional(),
      }),
    )
    .query(async ({ input }) => {
      const response = await apiClient.skills.matchMembers(
        input.slugs,
        input.limit,
      );
      if (response.error || !response.data) {
        throw new Error(response.error ?? "Failed to match members");
      }
      const result = skillMemberMatchListSchema.safeParse(response.data);
      if (!result.success) throw invalidSkillContract();
      return result.data;
    }),
});
