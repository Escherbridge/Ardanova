import { z } from 'zod';

export const SkillNodeScalarFieldEnumSchema = z.enum(['id','slug','label','tier','parentId','sortOrder','aliases','status','mergedIntoId','createdByUserId','isActive','createdAt','updatedAt']);

export default SkillNodeScalarFieldEnumSchema;
