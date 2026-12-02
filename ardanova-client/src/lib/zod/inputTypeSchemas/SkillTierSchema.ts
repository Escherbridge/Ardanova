import { z } from 'zod';

export const SkillTierSchema = z.enum(['CATEGORY','SPECIALTY','SKILL']);

export type SkillTierType = `${z.infer<typeof SkillTierSchema>}`

export default SkillTierSchema;
