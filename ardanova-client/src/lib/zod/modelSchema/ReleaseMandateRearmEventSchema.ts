import { z } from 'zod';

/////////////////////////////////////////
// RELEASE MANDATE REARM EVENT SCHEMA
/////////////////////////////////////////

export const ReleaseMandateRearmEventSchema = z.object({
  id: z.cuid(),
  tokenAllocationId: z.string(),
  holdId: z.string().nullable(),
  actorUserId: z.string().nullable(),
  reason: z.string().nullable(),
  mandateIdsJson: z.string(),
  outcome: z.string(),
  refusalCode: z.string().nullable(),
  createdAt: z.coerce.date(),
})

export type ReleaseMandateRearmEvent = z.infer<typeof ReleaseMandateRearmEventSchema>

export default ReleaseMandateRearmEventSchema;
