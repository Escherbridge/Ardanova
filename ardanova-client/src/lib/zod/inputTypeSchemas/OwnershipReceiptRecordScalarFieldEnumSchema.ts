import { z } from 'zod';

export const OwnershipReceiptRecordScalarFieldEnumSchema = z.enum(['id','userId','projectId','projectTokenConfigId','holderClass','receiptNumber','allocationOrSaleId','unitsAmount','fiatMinorUnits','currencyCode','contentHash','azoaReceiptId','verificationStatus','issuedAt']);

export default OwnershipReceiptRecordScalarFieldEnumSchema;
