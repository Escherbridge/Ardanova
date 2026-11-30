import { z } from 'zod';

export const AccountHandoffAttemptScalarFieldEnumSchema = z.enum(['id','userId','requestId','state','expiresAt','previousAttemptId','lastCheckedAt','resolvedAt','createdAt','updatedAt']);

export default AccountHandoffAttemptScalarFieldEnumSchema;
