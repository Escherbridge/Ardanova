import { z } from 'zod';

export const PushSubscriptionScalarFieldEnumSchema = z.enum(['id','userId','endpoint','p256dh','auth','userAgent','createdAt','lastSeenAt','lastFailedAt','revokedAt']);

export default PushSubscriptionScalarFieldEnumSchema;
