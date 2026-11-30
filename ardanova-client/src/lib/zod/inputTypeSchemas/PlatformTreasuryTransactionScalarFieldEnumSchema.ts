import { z } from 'zod';

export const PlatformTreasuryTransactionScalarFieldEnumSchema = z.enum(['id','type','amount','fromBucket','toBucket','relatedProjectId','relatedPayoutRequestId','description','balanceAfter','amountMinorUnits','balanceAfterMinorUnits','azoaOperationId','azoaIdempotencyKey','azoaReceiptReference','chainAssetId','projectTreasuryAddress','platformAmountBaseUnits','requestKey','createdAt']);

export default PlatformTreasuryTransactionScalarFieldEnumSchema;
