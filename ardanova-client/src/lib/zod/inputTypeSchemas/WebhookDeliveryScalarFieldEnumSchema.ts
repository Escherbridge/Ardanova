import { z } from 'zod';

export const WebhookDeliveryScalarFieldEnumSchema = z.enum(['id','subscriptionId','eventId','eventType','payloadJson','attemptCount','status','lastHttpStatus','lastError','nextAttemptAt','createdAt','deliveredAt']);

export default WebhookDeliveryScalarFieldEnumSchema;
