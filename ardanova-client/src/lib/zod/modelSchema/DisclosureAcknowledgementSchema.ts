import { z } from 'zod';

/////////////////////////////////////////
// DISCLOSURE ACKNOWLEDGEMENT SCHEMA
/////////////////////////////////////////

export const DisclosureAcknowledgementSchema = z.object({
  id: z.cuid(),
  userId: z.string(),
  disclosureVersionId: z.string(),
  contextKey: z.string(),
  acceptedAt: z.coerce.date(),
})

export type DisclosureAcknowledgement = z.infer<typeof DisclosureAcknowledgementSchema>

export default DisclosureAcknowledgementSchema;
