import { z } from 'zod';
import { AccountHandoffAttemptStateSchema } from '../inputTypeSchemas/AccountHandoffAttemptStateSchema'

/////////////////////////////////////////
// ACCOUNT HANDOFF ATTEMPT SCHEMA
/////////////////////////////////////////

export const AccountHandoffAttemptSchema = z.object({
  state: AccountHandoffAttemptStateSchema,
  id: z.cuid(),
  userId: z.string(),
  requestId: z.string(),
  expiresAt: z.coerce.date().nullable(),
  previousAttemptId: z.string().nullable(),
  lastCheckedAt: z.coerce.date().nullable(),
  resolvedAt: z.coerce.date().nullable(),
  createdAt: z.coerce.date(),
  updatedAt: z.coerce.date(),
})

export type AccountHandoffAttempt = z.infer<typeof AccountHandoffAttemptSchema>

export default AccountHandoffAttemptSchema;
