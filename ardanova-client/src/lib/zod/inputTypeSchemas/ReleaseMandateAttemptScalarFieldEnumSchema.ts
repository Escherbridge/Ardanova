import { z } from 'zod';

export const ReleaseMandateAttemptScalarFieldEnumSchema = z.enum(['id','tokenAllocationId','holdId','windowKey','requestKey','state','attemptCount','nextAttemptAt','leaseUntil','nodeReceiptReference','mandateId','expiresAt','requestPayloadHash','failureCode','lastFailureMessage','createdAt','updatedAt']);

export default ReleaseMandateAttemptScalarFieldEnumSchema;
