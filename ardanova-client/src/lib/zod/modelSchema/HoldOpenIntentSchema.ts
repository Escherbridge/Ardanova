import { z } from 'zod';
import { HoldOpenIntentStateSchema } from '../inputTypeSchemas/HoldOpenIntentStateSchema'

/////////////////////////////////////////
// HOLD OPEN INTENT SCHEMA
/////////////////////////////////////////

export const HoldOpenIntentSchema = z.object({
  state: HoldOpenIntentStateSchema,
  id: z.cuid(),
  holdChain: z.string(),
  holdId: z.string(),
  purpose: z.string(),
  assetId: z.string(),
  amountBaseUnits: z.string(),
  reservePartition: z.string().nullable(),
  recipientAvatarId: z.string().nullable(),
  recipientUserId: z.string().nullable(),
  projectTokenConfigId: z.string().nullable(),
  taskCommerceAgreementId: z.string().nullable(),
  tokenAllocationId: z.string().nullable(),
  nodeState: z.string().nullable(),
  sweepAttemptCount: z.number().int(),
  lastSweptAt: z.coerce.date().nullable(),
  nextSweepAt: z.coerce.date().nullable(),
  failureCode: z.string().nullable(),
  resolvedAt: z.coerce.date().nullable(),
  createdAt: z.coerce.date(),
  updatedAt: z.coerce.date(),
})

export type HoldOpenIntent = z.infer<typeof HoldOpenIntentSchema>

export default HoldOpenIntentSchema;
