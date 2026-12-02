import { z } from "zod";

/** Where the work happens. See ardanova-backend-api-mcp Application/Geo/AGENTS.md. */
export const WORK_MODES = ["REMOTE", "ON_SITE", "HYBRID"] as const;
export type WorkMode = (typeof WORK_MODES)[number];

export const workModeSchema = z.enum(WORK_MODES);

export const WORK_MODE_LABELS: Record<WorkMode, string> = {
  REMOTE: "Remote",
  ON_SITE: "On-site",
  HYBRID: "Hybrid",
};

/** The shared place shape as the API returns it. */
export interface PlaceDto {
  id: string;
  label: string;
  latitude: number;
  longitude: number;
  locality?: string | null;
  region?: string | null;
  country?: string | null;
  countryCode?: string | null;
  serviceRadiusKm?: number | null;
  isApproximate?: boolean;
}

/** A place picked in place search and sent back with a create or update. */
export const placeInputSchema = z.object({
  label: z.string().min(1).max(200),
  latitude: z.number().min(-90).max(90),
  longitude: z.number().min(-180).max(180),
  locality: z.string().max(120).optional(),
  region: z.string().max(120).optional(),
  country: z.string().max(120).optional(),
  countryCode: z.string().max(8).optional(),
  serviceRadiusKm: z.number().min(0).max(100).optional(),
  source: z.string().max(40).optional(),
});
export type PlaceInput = z.infer<typeof placeInputSchema>;

/** The place and mode fields every create/update form can carry. */
export const placeFieldsSchema = z.object({
  workMode: workModeSchema.optional(),
  place: placeInputSchema.optional(),
});

/** Search-side "near" inputs shared by the opportunity, project and task lists. */
export const nearInputSchema = z.object({
  lat: z.number().min(-90).max(90).optional(),
  lng: z.number().min(-180).max(180).optional(),
  radiusKm: z.number().min(1).max(500).optional(),
  includeRemote: z.boolean().optional(),
  workMode: workModeSchema.optional(),
});
export type NearInput = z.infer<typeof nearInputSchema>;

/** The API's place shape on a read; tolerant of nulls so an older API still parses. */
export const placeDtoSchema = z.object({
  id: z.string(),
  label: z.string(),
  latitude: z.number(),
  longitude: z.number(),
  locality: z.string().nullable().optional(),
  region: z.string().nullable().optional(),
  country: z.string().nullable().optional(),
  countryCode: z.string().nullable().optional(),
  serviceRadiusKm: z.number().nullable().optional(),
  isApproximate: z.boolean().optional(),
});
