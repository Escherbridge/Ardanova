import { z } from 'zod';

/////////////////////////////////////////
// WEBHOOK DELIVERY SCHEMA
/////////////////////////////////////////

export const WebhookDeliverySchema = z.object({
  id: z.cuid(),
  subscriptionId: z.string(),
  eventId: z.string(),
  eventType: z.string(),
  payloadJson: z.string(),
  attemptCount: z.number().int(),
  status: z.string(),
  lastHttpStatus: z.number().int().nullable(),
  lastError: z.string().nullable(),
  nextAttemptAt: z.coerce.date().nullable(),
  createdAt: z.coerce.date(),
  deliveredAt: z.coerce.date().nullable(),
})

export type WebhookDelivery = z.infer<typeof WebhookDeliverySchema>

export default WebhookDeliverySchema;
