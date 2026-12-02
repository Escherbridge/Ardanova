import { z } from 'zod';
import { SkillTierSchema } from '../inputTypeSchemas/SkillTierSchema'
import { SkillStatusSchema } from '../inputTypeSchemas/SkillStatusSchema'

/////////////////////////////////////////
// SKILL NODE SCHEMA
/////////////////////////////////////////

export const SkillNodeSchema = z.object({
  tier: SkillTierSchema,
  status: SkillStatusSchema,
  id: z.cuid(),
  slug: z.string(),
  label: z.string(),
  parentId: z.string().nullable(),
  sortOrder: z.number().int(),
  aliases: z.string().nullable(),
  mergedIntoId: z.string().nullable(),
  createdByUserId: z.string().nullable(),
  isActive: z.boolean(),
  createdAt: z.coerce.date(),
  updatedAt: z.coerce.date(),
})

export type SkillNode = z.infer<typeof SkillNodeSchema>

export default SkillNodeSchema;
