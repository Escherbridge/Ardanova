import { z } from 'zod';

/////////////////////////////////////////
// AGENT TOKEN SCHEMA
/////////////////////////////////////////

export const AgentTokenSchema = z.object({
  id: z.cuid(),
  userId: z.string(),
  label: z.string(),
  tokenHash: z.string(),
  tokenPrefix: z.string(),
  scopes: z.string().array(),
  expiresAt: z.coerce.date(),
  lastUsedAt: z.coerce.date().nullable(),
  revokedAt: z.coerce.date().nullable(),
  createdAt: z.coerce.date(),
})

export type AgentToken = z.infer<typeof AgentTokenSchema>

export default AgentTokenSchema;
