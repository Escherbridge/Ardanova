import { z } from 'zod';

/////////////////////////////////////////
// USER SKILL SCHEMA
/////////////////////////////////////////

export const UserSkillSchema = z.object({
  id: z.cuid(),
  userId: z.string(),
  skill: z.string(),
  level: z.number().int(),
  skillNodeId: z.string().nullable(),
})

export type UserSkill = z.infer<typeof UserSkillSchema>

export default UserSkillSchema;
