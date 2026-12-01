import { z } from 'zod';

export const FeedActivityScalarFieldEnumSchema = z.enum(['id','postId','kind','state','actorId','occurredAt','sourceKey','createdAt']);

export default FeedActivityScalarFieldEnumSchema;
