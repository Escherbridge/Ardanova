import { z } from 'zod';

export const ReleaseMandateAttemptStateSchema = z.enum(['PENDING','UNKNOWN','RELEASED','REFUSED','NEEDS_REVIEW']);

export type ReleaseMandateAttemptStateType = `${z.infer<typeof ReleaseMandateAttemptStateSchema>}`

export default ReleaseMandateAttemptStateSchema;
