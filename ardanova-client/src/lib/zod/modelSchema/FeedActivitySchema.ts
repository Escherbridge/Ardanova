import { z } from 'zod';

/////////////////////////////////////////
// FEED ACTIVITY SCHEMA
/////////////////////////////////////////

export const FeedActivitySchema = z.object({
  id: z.cuid(),
  postId: z.string(),
  kind: z.string(),
  state: z.string().nullable(),
  text: z.string().nullable(),
  actorId: z.string().nullable(),
  occurredAt: z.coerce.date(),
  sourceKey: z.string(),
  createdAt: z.coerce.date(),
})

export type FeedActivity = z.infer<typeof FeedActivitySchema>

export default FeedActivitySchema;
