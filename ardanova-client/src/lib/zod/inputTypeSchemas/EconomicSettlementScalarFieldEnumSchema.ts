import { z } from 'zod';

export const EconomicSettlementScalarFieldEnumSchema = z.enum(['id','kind','status','idempotencyKey','externalEventId','beneficiaryUserId','authorizedByUserId','projectId','taskId','escrowId','assetCode','assetDefinitionId','projectTokenPolicyId','equityOrRedemptionRightPolicyId','eligibilityDecisionId','amount','scale','termsSnapshot','azoaOperationId','azoaReceipt','azoaReplayed','azoaGrossBaseUnits','azoaFeeBaseUnits','azoaNetBaseUnits','failureCode','failureDetail','valueKeyFingerprint','sendStartedAt','version','createdAt','authorizedAt','submittedAt','confirmedAt','updatedAt']);

export default EconomicSettlementScalarFieldEnumSchema;
