import { z } from 'zod';

/////////////////////////////////////////
// DISCLOSURE VERSION SCHEMA
/////////////////////////////////////////

export const DisclosureVersionSchema = z.object({
  id: z.cuid(),
  scope: z.string(),
  version: z.string(),
  textHash: z.string(),
  body: z.string(),
  publishedAt: z.coerce.date(),
  supersededAt: z.coerce.date().nullable(),
  createdAt: z.coerce.date(),
})

export type DisclosureVersion = z.infer<typeof DisclosureVersionSchema>

export default DisclosureVersionSchema;
