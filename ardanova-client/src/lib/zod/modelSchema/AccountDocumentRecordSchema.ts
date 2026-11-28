import { z } from 'zod';

/////////////////////////////////////////
// ACCOUNT DOCUMENT RECORD SCHEMA
/////////////////////////////////////////

export const AccountDocumentRecordSchema = z.object({
  id: z.cuid(),
  userId: z.string(),
  documentType: z.string(),
  title: z.string(),
  periodStart: z.coerce.date().nullable(),
  periodEnd: z.coerce.date().nullable(),
  summaryJson: z.string(),
  contentHash: z.string(),
  downloadUrl: z.string().nullable(),
  generatedAt: z.coerce.date(),
})

export type AccountDocumentRecord = z.infer<typeof AccountDocumentRecordSchema>

export default AccountDocumentRecordSchema;
