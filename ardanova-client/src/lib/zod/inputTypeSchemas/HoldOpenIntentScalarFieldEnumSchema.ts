import { z } from 'zod';

export const HoldOpenIntentScalarFieldEnumSchema = z.enum(['id','holdChain','holdId','purpose','assetId','amountBaseUnits','reservePartition','recipientAvatarId','recipientUserId','projectTokenConfigId','taskCommerceAgreementId','tokenAllocationId','state','nodeState','sweepAttemptCount','lastSweptAt','nextSweepAt','failureCode','resolvedAt','createdAt','updatedAt']);

export default HoldOpenIntentScalarFieldEnumSchema;
