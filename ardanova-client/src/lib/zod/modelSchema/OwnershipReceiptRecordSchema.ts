import { z } from 'zod';

/////////////////////////////////////////
// OWNERSHIP RECEIPT RECORD SCHEMA
/////////////////////////////////////////

export const OwnershipReceiptRecordSchema = z.object({
  id: z.cuid(),
  userId: z.string(),
  projectId: z.string().nullable(),
  projectTokenConfigId: z.string().nullable(),
  holderClass: z.string(),
  receiptNumber: z.string(),
  allocationOrSaleId: z.string(),
  unitsAmount: z.string(),
  fiatMinorUnits: z.bigint(),
  currencyCode: z.string(),
  contentHash: z.string(),
  azoaReceiptId: z.string().nullable(),
  verificationStatus: z.string(),
  issuedAt: z.coerce.date(),
})

export type OwnershipReceiptRecord = z.infer<typeof OwnershipReceiptRecordSchema>

export default OwnershipReceiptRecordSchema;
