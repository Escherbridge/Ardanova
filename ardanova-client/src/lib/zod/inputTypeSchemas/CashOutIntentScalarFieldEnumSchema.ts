import { z } from 'zod';

export const CashOutIntentScalarFieldEnumSchema = z.enum(['id','userId','avatarId','requestKey','amountMinorUnits','currencyCode','state','nodeIntentId','nodeStatus','failureCode','lastCheckedAt','paidAt','reversedAt','reversalReasonCode','reversalReceiptReference','resolvedAt','attemptCount','createdAt','updatedAt']);

export default CashOutIntentScalarFieldEnumSchema;
