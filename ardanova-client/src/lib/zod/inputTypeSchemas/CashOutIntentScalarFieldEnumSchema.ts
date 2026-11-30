import { z } from 'zod';

export const CashOutIntentScalarFieldEnumSchema = z.enum(['id','userId','avatarId','requestKey','amountMinorUnits','currencyCode','state','nodeIntentId','nodeStatus','failureCode','lastCheckedAt','paidAt','reversedAt','reversalReasonCode','reversalReceiptReference','resolvedAt','createdAt','updatedAt']);

export default CashOutIntentScalarFieldEnumSchema;
