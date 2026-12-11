import { z } from 'zod';

/////////////////////////////////////////
// PUSH SUBSCRIPTION SCHEMA
/////////////////////////////////////////

export const PushSubscriptionSchema = z.object({
  id: z.cuid(),
  userId: z.string(),
  endpoint: z.string(),
  p256dh: z.string(),
  auth: z.string(),
  userAgent: z.string().nullable(),
  createdAt: z.coerce.date(),
  lastSeenAt: z.coerce.date(),
  lastFailedAt: z.coerce.date().nullable(),
  revokedAt: z.coerce.date().nullable(),
})

export type PushSubscription = z.infer<typeof PushSubscriptionSchema>

export default PushSubscriptionSchema;
