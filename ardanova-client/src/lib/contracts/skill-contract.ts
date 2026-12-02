import { z } from "zod";

/** One node of the skill tree as the .NET SkillNodeDto serializes it. Extra fields parse rather than fail. */
export const skillNodeSchema = z.object({
  slug: z.string().min(1),
  label: z.string().min(1),
  /** CATEGORY, SPECIALTY or SKILL (a newer API may add tiers). */
  tier: z.string(),
  /** CURATED, or UNREVIEWED for a skill a member added. */
  status: z.string(),
  parentSlug: z.string().nullable(),
  /** Labels from the top down to this node's parent. */
  path: z.array(z.string()),
  created: z.boolean().optional(),
});

export const skillNodeListSchema = z.array(skillNodeSchema);

export type SkillNode = z.infer<typeof skillNodeSchema>;

/** The part of a skill a chip needs, and what a form keeps while editing. */
export interface SelectedSkill {
  slug: string;
  label: string;
}

export const skillMemberMatchSchema = z.object({
  userId: z.string(),
  name: z.string().nullable(),
  image: z.string().nullable(),
  matchedCount: z.number().int(),
  requestedCount: z.number().int(),
  matchedSkills: z.array(z.string()),
});

export const skillMemberMatchListSchema = z.array(skillMemberMatchSchema);

export type SkillMemberMatch = z.infer<typeof skillMemberMatchSchema>;
