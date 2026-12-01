import { z } from 'zod';

export const ReleaseTermsAcknowledgementScalarFieldEnumSchema = z.enum(['id','userId','tokenAllocationId','holdId','holdVersion','definitionHash','disclosureVersionId','acknowledgedAt']);

export default ReleaseTermsAcknowledgementScalarFieldEnumSchema;
