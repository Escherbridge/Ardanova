import { z } from 'zod';

/////////////////////////////////////////
// PLACE SCHEMA
/////////////////////////////////////////

export const PlaceSchema = z.object({
  id: z.cuid(),
  label: z.string(),
  latitude: z.number(),
  longitude: z.number(),
  locality: z.string().nullable(),
  region: z.string().nullable(),
  country: z.string().nullable(),
  countryCode: z.string().nullable(),
  serviceRadiusKm: z.number().nullable(),
  isApproximate: z.boolean(),
  source: z.string(),
  createdAt: z.coerce.date(),
})

export type Place = z.infer<typeof PlaceSchema>

export default PlaceSchema;
