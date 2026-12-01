import { z } from 'zod';

export const FeedSubjectKindSchema = z.enum(['NOTE','PROJECT','TASK','OPPORTUNITY','EVENT','GUILD','PROPOSAL','PRODUCT','MEMBER']);

export type FeedSubjectKindType = `${z.infer<typeof FeedSubjectKindSchema>}`

export default FeedSubjectKindSchema;
