import { z } from 'zod';

export const OpportunitySkillScalarFieldEnumSchema = z.enum(['id','opportunityId','skillNodeId','createdAt']);

export default OpportunitySkillScalarFieldEnumSchema;
