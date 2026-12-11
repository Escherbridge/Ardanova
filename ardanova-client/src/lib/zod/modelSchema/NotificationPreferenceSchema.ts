import { z } from 'zod';

/////////////////////////////////////////
// NOTIFICATION PREFERENCE SCHEMA
/////////////////////////////////////////

export const NotificationPreferenceSchema = z.object({
  userId: z.string(),
  emailEnabled: z.boolean(),
  pushEnabled: z.boolean(),
  quietStart: z.string().nullable(),
  quietEnd: z.string().nullable(),
  timezone: z.string(),
  updatedAt: z.coerce.date(),
})

export type NotificationPreference = z.infer<typeof NotificationPreferenceSchema>

export default NotificationPreferenceSchema;
