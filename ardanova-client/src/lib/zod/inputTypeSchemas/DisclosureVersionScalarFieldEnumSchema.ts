import { z } from 'zod';

export const DisclosureVersionScalarFieldEnumSchema = z.enum(['id','scope','version','textHash','body','publishedAt','supersededAt','createdAt']);

export default DisclosureVersionScalarFieldEnumSchema;
