import { z } from 'zod';

export const TagScalarFieldEnumSchema = z.enum(['id','slug','label','kind','description','parentId','sectorCode','colorToken','sortOrder','isActive','createdAt','updatedAt']);

export default TagScalarFieldEnumSchema;
