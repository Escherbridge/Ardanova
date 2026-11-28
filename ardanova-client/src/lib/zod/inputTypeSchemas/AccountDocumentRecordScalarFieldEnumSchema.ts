import { z } from 'zod';

export const AccountDocumentRecordScalarFieldEnumSchema = z.enum(['id','userId','documentType','title','periodStart','periodEnd','summaryJson','contentHash','downloadUrl','generatedAt']);

export default AccountDocumentRecordScalarFieldEnumSchema;
