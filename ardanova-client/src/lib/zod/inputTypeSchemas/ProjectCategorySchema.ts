import { z } from 'zod';

export const ProjectCategorySchema = z.enum(['TECHNOLOGY','HEALTHCARE','EDUCATION','ENVIRONMENT','SOCIAL_IMPACT','BUSINESS','ARTS_CULTURE','AGRICULTURE','FINANCE','OTHER','CONSTRUCTION','MANUFACTURING','ENERGY','TRANSPORT_LOGISTICS','CIVIC','ROBOTICS','WATER_SANITATION','RESEARCH','HOUSING','RETAIL','FOOD_BEVERAGE']);

export type ProjectCategoryType = `${z.infer<typeof ProjectCategorySchema>}`

export default ProjectCategorySchema;
