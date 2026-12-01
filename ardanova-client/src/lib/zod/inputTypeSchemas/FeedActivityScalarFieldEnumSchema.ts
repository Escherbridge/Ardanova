import { z } from 'zod';

export const FeedActivityScalarFieldEnumSchema = z.enum(['id','postId','kind','state','text','actorId','occurredAt','sourceKey','createdAt']);

export default FeedActivityScalarFieldEnumSchema;
