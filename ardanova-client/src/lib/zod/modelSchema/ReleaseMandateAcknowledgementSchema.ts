import { z } from 'zod';

/////////////////////////////////////////
// RELEASE MANDATE ACKNOWLEDGEMENT SCHEMA
/////////////////////////////////////////

export const ReleaseMandateAcknowledgementSchema = z.object({
  id: z.cuid(),
  tokenAllocationId: z.string(),
  mandateId: z.string(),
  acknowledgedByUserId: z.string(),
  acknowledgedAt: z.coerce.date(),
  note: z.string().nullable(),
})

export type ReleaseMandateAcknowledgement = z.infer<typeof ReleaseMandateAcknowledgementSchema>

export default ReleaseMandateAcknowledgementSchema;
