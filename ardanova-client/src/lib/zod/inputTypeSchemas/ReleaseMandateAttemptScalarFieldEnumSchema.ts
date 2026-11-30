import { z } from 'zod';

export const ReleaseMandateAttemptScalarFieldEnumSchema = z.enum(['id','tokenAllocationId','holdId','windowKey','requestKey','state','attemptCount','nextAttemptAt','leaseUntil','nodeReceiptReference','failureCode','createdAt','updatedAt']);

export default ReleaseMandateAttemptScalarFieldEnumSchema;
