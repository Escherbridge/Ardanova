import { z } from 'zod';

/////////////////////////////////////////
// OPPORTUNITY SKILL SCHEMA
/////////////////////////////////////////

export const OpportunitySkillSchema = z.object({
  id: z.cuid(),
  opportunityId: z.string(),
  skillNodeId: z.string(),
  createdAt: z.coerce.date(),
})

export type OpportunitySkill = z.infer<typeof OpportunitySkillSchema>

export default OpportunitySkillSchema;
