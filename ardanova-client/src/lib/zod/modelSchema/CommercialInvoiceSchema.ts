import { z } from 'zod';

/////////////////////////////////////////
// COMMERCIAL INVOICE SCHEMA
/////////////////////////////////////////

export const CommercialInvoiceSchema = z.object({
  id: z.cuid(),
  userId: z.string(),
  projectId: z.string().nullable(),
  invoiceNumber: z.string(),
  title: z.string(),
  currencyCode: z.string(),
  subtotalMinorUnits: z.bigint(),
  feeMinorUnits: z.bigint(),
  totalMinorUnits: z.bigint(),
  status: z.string(),
  dueAt: z.coerce.date().nullable(),
  signedPaymentLink: z.string().nullable(),
  lineItemsJson: z.string(),
  createdAt: z.coerce.date(),
  paidAt: z.coerce.date().nullable(),
  voidedAt: z.coerce.date().nullable(),
})

export type CommercialInvoice = z.infer<typeof CommercialInvoiceSchema>

export default CommercialInvoiceSchema;
