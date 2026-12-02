import { z } from 'zod';

export const ProjectScalarFieldEnumSchema = z.enum(['id','title','slug','description','summary','problemStatement','solution','categories','projectType','duration','status','fundingGoal','fundingGoalUnit','currentFunding','supportersCount','votesCount','viewsCount','featured','isTrending','trendingScore','trendingRank','trendingAt','tags','images','videos','documents','mediaPaths','targetAudience','expectedImpact','timeline','createdAt','updatedAt','publishedAt','fundedAt','completedAt','commerceEnabled','storefrontDescription','createdById','assignedGuildId','workMode','placeId']);

export default ProjectScalarFieldEnumSchema;
