import { z } from 'zod';

export const AccountHandoffAttemptScalarFieldEnumSchema = z.enum(['id','userId','requestId','state','expiresAt','createdAt','updatedAt']);

export default AccountHandoffAttemptScalarFieldEnumSchema;
