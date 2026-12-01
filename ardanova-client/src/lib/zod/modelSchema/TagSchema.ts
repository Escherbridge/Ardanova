import { z } from 'zod';

/////////////////////////////////////////
// TAG SCHEMA
/////////////////////////////////////////

export const TagSchema = z.object({
  id: z.cuid(),
  slug: z.string(),
  label: z.string(),
  kind: z.string(),
  description: z.string().nullable(),
  parentId: z.string().nullable(),
  sectorCode: z.string().nullable(),
  colorToken: z.string().nullable(),
  sortOrder: z.number().int(),
  isActive: z.boolean(),
  createdAt: z.coerce.date(),
  updatedAt: z.coerce.date(),
})

export type Tag = z.infer<typeof TagSchema>

export default TagSchema;
