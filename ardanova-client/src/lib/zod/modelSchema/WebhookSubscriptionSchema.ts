import { z } from 'zod';

/////////////////////////////////////////
// WEBHOOK SUBSCRIPTION SCHEMA
/////////////////////////////////////////

export const WebhookSubscriptionSchema = z.object({
  id: z.cuid(),
  ownerUserId: z.string(),
  scopeType: z.string(),
  scopeId: z.string(),
  targetUrl: z.string(),
  signingSecretEnc: z.string(),
  secretPrefix: z.string(),
  eventTypes: z.string().array(),
  active: z.boolean(),
  createdAt: z.coerce.date(),
  updatedAt: z.coerce.date(),
})

export type WebhookSubscription = z.infer<typeof WebhookSubscriptionSchema>

export default WebhookSubscriptionSchema;
