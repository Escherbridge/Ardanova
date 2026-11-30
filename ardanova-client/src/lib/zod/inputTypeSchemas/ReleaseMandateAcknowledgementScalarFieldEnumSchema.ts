import { z } from 'zod';

export const ReleaseMandateAcknowledgementScalarFieldEnumSchema = z.enum(['id','tokenAllocationId','mandateId','acknowledgedByUserId','acknowledgedAt','note']);

export default ReleaseMandateAcknowledgementScalarFieldEnumSchema;
