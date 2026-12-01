import { z } from 'zod';

/////////////////////////////////////////
// PROJECT TAG SCHEMA
/////////////////////////////////////////

export const ProjectTagSchema = z.object({
  id: z.cuid(),
  projectId: z.string(),
  tagId: z.string(),
  createdAt: z.coerce.date(),
})

export type ProjectTag = z.infer<typeof ProjectTagSchema>

export default ProjectTagSchema;
