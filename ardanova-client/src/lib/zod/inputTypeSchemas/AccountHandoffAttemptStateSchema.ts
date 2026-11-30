import { z } from 'zod';

export const AccountHandoffAttemptStateSchema = z.enum(['REQUESTED','PENDING','APPROVING','APPROVED','DECLINED','EXPIRED']);

export type AccountHandoffAttemptStateType = `${z.infer<typeof AccountHandoffAttemptStateSchema>}`

export default AccountHandoffAttemptStateSchema;
