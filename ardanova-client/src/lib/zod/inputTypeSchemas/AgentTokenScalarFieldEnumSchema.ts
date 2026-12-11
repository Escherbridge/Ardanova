import { z } from 'zod';

export const AgentTokenScalarFieldEnumSchema = z.enum(['id','userId','label','tokenHash','tokenPrefix','scopes','expiresAt','lastUsedAt','revokedAt','createdAt']);

export default AgentTokenScalarFieldEnumSchema;
