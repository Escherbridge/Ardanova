import { z } from 'zod';

export const SkillStatusSchema = z.enum(['CURATED','UNREVIEWED','MERGED']);

export type SkillStatusType = `${z.infer<typeof SkillStatusSchema>}`

export default SkillStatusSchema;
