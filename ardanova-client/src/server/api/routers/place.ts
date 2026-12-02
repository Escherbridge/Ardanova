import { z } from "zod";
import { createTRPCRouter, protectedProcedure } from "~/server/api/trpc";
import { apiClient } from "~/lib/api";
import { placeInputSchema } from "~/lib/geo/types";

export const placeRouter = createTRPCRouter({
  // Place search runs on submit, never per keystroke: the provider's policy forbids autocomplete.
  search: protectedProcedure
    .input(z.object({ q: z.string().min(3).max(120) }))
    .query(async ({ input }) => {
      const response = await apiClient.places.search(input.q);
      if (response.error || !response.data) {
        throw new Error(response.error ?? "Place search is unavailable");
      }
      return response.data;
    }),

  myArea: protectedProcedure.query(async () => {
    const response = await apiClient.places.getMyArea();
    if (response.error || !response.data) {
      throw new Error(response.error ?? "Failed to load your area");
    }
    return response.data;
  }),

  setMyArea: protectedProcedure
    .input(
      z.object({
        place: placeInputSchema.nullable(),
        travelRadiusKm: z.number().int().min(0).max(500).nullable(),
      }),
    )
    .mutation(async ({ input }) => {
      const response = await apiClient.places.setMyArea(input);
      if (response.error || !response.data) {
        throw new Error(response.error ?? "Failed to save your area");
      }
      return response.data;
    }),
});
