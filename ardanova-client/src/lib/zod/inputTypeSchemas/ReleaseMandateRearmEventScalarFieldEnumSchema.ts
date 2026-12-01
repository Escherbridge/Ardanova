import { z } from 'zod';

export const ReleaseMandateRearmEventScalarFieldEnumSchema = z.enum(['id','tokenAllocationId','holdId','actorUserId','reason','mandateIdsJson','outcome','refusalCode','createdAt']);

export default ReleaseMandateRearmEventScalarFieldEnumSchema;
