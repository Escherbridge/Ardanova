import { z } from 'zod';

export const ProjectTagScalarFieldEnumSchema = z.enum(['id','projectId','tagId','createdAt']);

export default ProjectTagScalarFieldEnumSchema;
