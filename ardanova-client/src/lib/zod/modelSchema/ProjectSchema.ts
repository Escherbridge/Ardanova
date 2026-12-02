import { z } from 'zod';
import { Prisma } from '@prisma/client'
import { ProjectTypeSchema } from '../inputTypeSchemas/ProjectTypeSchema'
import { ProjectDurationSchema } from '../inputTypeSchemas/ProjectDurationSchema'
import { ProjectStatusSchema } from '../inputTypeSchemas/ProjectStatusSchema'
import { WorkModeSchema } from '../inputTypeSchemas/WorkModeSchema'

/////////////////////////////////////////
// PROJECT SCHEMA
/////////////////////////////////////////

export const ProjectSchema = z.object({
  projectType: ProjectTypeSchema,
  duration: ProjectDurationSchema.nullable(),
  status: ProjectStatusSchema,
  workMode: WorkModeSchema,
  id: z.cuid(),
  title: z.string(),
  slug: z.string(),
  description: z.string(),
  summary: z.string().nullable(),
  problemStatement: z.string(),
  solution: z.string(),
  categories: z.string(),
  fundingGoal: z.instanceof(Prisma.Decimal, { message: "Field 'fundingGoal' must be a Decimal. Location: ['Models', 'Project']"}).nullable(),
  fundingGoalUnit: z.string(),
  currentFunding: z.instanceof(Prisma.Decimal, { message: "Field 'currentFunding' must be a Decimal. Location: ['Models', 'Project']"}),
  supportersCount: z.number().int(),
  votesCount: z.number().int(),
  viewsCount: z.number().int(),
  featured: z.boolean(),
  isTrending: z.boolean(),
  trendingScore: z.instanceof(Prisma.Decimal, { message: "Field 'trendingScore' must be a Decimal. Location: ['Models', 'Project']"}),
  trendingRank: z.number().int().nullable(),
  trendingAt: z.coerce.date().nullable(),
  tags: z.string().nullable(),
  images: z.string().nullable(),
  videos: z.string().nullable(),
  documents: z.string().nullable(),
  mediaPaths: z.string(),
  targetAudience: z.string().nullable(),
  expectedImpact: z.string().nullable(),
  timeline: z.string().nullable(),
  createdAt: z.coerce.date(),
  updatedAt: z.coerce.date(),
  publishedAt: z.coerce.date().nullable(),
  fundedAt: z.coerce.date().nullable(),
  completedAt: z.coerce.date().nullable(),
  commerceEnabled: z.boolean(),
  storefrontDescription: z.string().nullable(),
  createdById: z.string(),
  assignedGuildId: z.string().nullable(),
  placeId: z.string().nullable(),
})

export type Project = z.infer<typeof ProjectSchema>

export default ProjectSchema;
