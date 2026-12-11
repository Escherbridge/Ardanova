import { z } from 'zod';

export const NotificationPreferenceScalarFieldEnumSchema = z.enum(['userId','emailEnabled','pushEnabled','quietStart','quietEnd','timezone','updatedAt']);

export default NotificationPreferenceScalarFieldEnumSchema;
