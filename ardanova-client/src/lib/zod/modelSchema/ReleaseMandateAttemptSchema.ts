import { z } from 'zod';
import { ReleaseMandateAttemptStateSchema } from '../inputTypeSchemas/ReleaseMandateAttemptStateSchema'

/////////////////////////////////////////
// RELEASE MANDATE ATTEMPT SCHEMA
/////////////////////////////////////////

export const ReleaseMandateAttemptSchema = z.object({
  state: ReleaseMandateAttemptStateSchema,
  id: z.cuid(),
  tokenAllocationId: z.string(),
  holdId: z.string(),
  windowKey: z.string(),
  requestKey: z.string(),
  attemptCount: z.number().int(),
  nextAttemptAt: z.coerce.date().nullable(),
  leaseUntil: z.coerce.date().nullable(),
  nodeReceiptReference: z.string().nullable(),
  mandateId: z.string().nullable(),
  expiresAt: z.coerce.date().nullable(),
  requestPayloadHash: z.string().nullable(),
  failureCode: z.string().nullable(),
  lastFailureMessage: z.string().nullable(),
  createdAt: z.coerce.date(),
  updatedAt: z.coerce.date(),
})

export type ReleaseMandateAttempt = z.infer<typeof ReleaseMandateAttemptSchema>

export default ReleaseMandateAttemptSchema;
