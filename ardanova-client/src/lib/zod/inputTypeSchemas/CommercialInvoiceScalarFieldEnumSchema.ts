import { z } from 'zod';

export const CommercialInvoiceScalarFieldEnumSchema = z.enum(['id','userId','projectId','invoiceNumber','title','currencyCode','subtotalMinorUnits','feeMinorUnits','totalMinorUnits','status','dueAt','signedPaymentLink','lineItemsJson','createdAt','paidAt','voidedAt']);

export default CommercialInvoiceScalarFieldEnumSchema;
