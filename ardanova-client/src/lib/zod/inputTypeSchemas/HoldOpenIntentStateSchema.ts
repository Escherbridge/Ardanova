import { z } from 'zod';

export const HoldOpenIntentStateSchema = z.enum(['PENDING','ADOPTED','RELEASED','FAILED']);

export type HoldOpenIntentStateType = `${z.infer<typeof HoldOpenIntentStateSchema>}`

export default HoldOpenIntentStateSchema;
