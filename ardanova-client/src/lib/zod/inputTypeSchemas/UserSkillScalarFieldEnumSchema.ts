import { z } from 'zod';

export const UserSkillScalarFieldEnumSchema = z.enum(['id','userId','skill','level','skillNodeId']);

export default UserSkillScalarFieldEnumSchema;
