import { z } from 'zod';

export const WorkModeSchema = z.enum(['REMOTE','ON_SITE','HYBRID']);

export type WorkModeType = `${z.infer<typeof WorkModeSchema>}`

export default WorkModeSchema;
