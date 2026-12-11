import { z } from 'zod';

export const WebhookSubscriptionScalarFieldEnumSchema = z.enum(['id','ownerUserId','scopeType','scopeId','targetUrl','signingSecretEnc','secretPrefix','eventTypes','active','createdAt','updatedAt']);

export default WebhookSubscriptionScalarFieldEnumSchema;
