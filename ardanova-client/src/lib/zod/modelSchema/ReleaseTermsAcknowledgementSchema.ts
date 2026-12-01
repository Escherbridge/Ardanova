import { z } from 'zod';

/////////////////////////////////////////
// RELEASE TERMS ACKNOWLEDGEMENT SCHEMA
/////////////////////////////////////////

export const ReleaseTermsAcknowledgementSchema = z.object({
  id: z.cuid(),
  userId: z.string(),
  tokenAllocationId: z.string(),
  holdId: z.string(),
  holdVersion: z.bigint(),
  definitionHash: z.string(),
  disclosureVersionId: z.string(),
  acknowledgedAt: z.coerce.date(),
})

export type ReleaseTermsAcknowledgement = z.infer<typeof ReleaseTermsAcknowledgementSchema>

export default ReleaseTermsAcknowledgementSchema;
