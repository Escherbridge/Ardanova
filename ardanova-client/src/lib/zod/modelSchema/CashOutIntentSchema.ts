import { z } from 'zod';
import { CashOutIntentStateSchema } from '../inputTypeSchemas/CashOutIntentStateSchema'

/////////////////////////////////////////
// CASH OUT INTENT SCHEMA
/////////////////////////////////////////

export const CashOutIntentSchema = z.object({
  state: CashOutIntentStateSchema,
  id: z.cuid(),
  userId: z.string(),
  avatarId: z.string(),
  requestKey: z.string(),
  amountMinorUnits: z.bigint(),
  currencyCode: z.string(),
  nodeIntentId: z.string().nullable(),
  nodeStatus: z.string().nullable(),
  failureCode: z.string().nullable(),
  lastCheckedAt: z.coerce.date().nullable(),
  paidAt: z.coerce.date().nullable(),
  reversedAt: z.coerce.date().nullable(),
  reversalReasonCode: z.string().nullable(),
  reversalReceiptReference: z.string().nullable(),
  resolvedAt: z.coerce.date().nullable(),
  attemptCount: z.number().int(),
  createdAt: z.coerce.date(),
  updatedAt: z.coerce.date(),
})

export type CashOutIntent = z.infer<typeof CashOutIntentSchema>

export default CashOutIntentSchema;
