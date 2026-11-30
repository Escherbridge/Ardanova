import { z } from 'zod';

export const CashOutIntentStateSchema = z.enum(['PENDING','SUBMITTED','PAID','FAILED','VOIDED','REVERSED']);

export type CashOutIntentStateType = `${z.infer<typeof CashOutIntentStateSchema>}`

export default CashOutIntentStateSchema;
