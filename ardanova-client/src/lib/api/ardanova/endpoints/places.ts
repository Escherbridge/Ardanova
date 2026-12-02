import { apiPath, query } from "../../path";
import { type BaseApiClient, type ApiResponse } from "../../base-client";
import type { PlaceDto, PlaceInput } from "~/lib/geo/types";

export interface PlaceSearchResponse {
  attribution: string;
  results: Array<{
    label: string;
    latitude: number;
    longitude: number;
    locality?: string | null;
    region?: string | null;
    country?: string | null;
    countryCode?: string | null;
  }>;
}

export interface MemberArea {
  place: PlaceDto | null;
  travelRadiusKm: number | null;
}

export class PlacesEndpoint {
  constructor(private client: BaseApiClient) {}

  /** Candidate places for text the person typed; the BFF geocodes server-side, cached and rate limited. */
  search(q: string): Promise<ApiResponse<PlaceSearchResponse>> {
    return this.client.get<PlaceSearchResponse>(
      apiPath`/api/places/search${query({ q })}`,
    );
  }

  getMyArea(): Promise<ApiResponse<MemberArea>> {
    return this.client.get<MemberArea>("/api/places/me/area");
  }

  /** The API snaps the point to a ~4 km cell before storing it; a null place clears the area. */
  setMyArea(data: {
    place: PlaceInput | null;
    travelRadiusKm: number | null;
  }): Promise<ApiResponse<MemberArea>> {
    return this.client.put<MemberArea>("/api/places/me/area", data);
  }
}
