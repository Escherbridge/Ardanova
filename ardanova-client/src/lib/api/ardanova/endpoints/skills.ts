import { apiPath, query } from "../../path";
import { type BaseApiClient, type ApiResponse } from "../../base-client";
import type {
  SkillMemberMatch,
  SkillNode,
} from "~/lib/contracts/skill-contract";

export type { SkillMemberMatch, SkillNode };

export class SkillsEndpoint {
  constructor(private client: BaseApiClient) {}

  /** Search every tier (`q`), list a node's children (`parent`), or with neither the categories. */
  search(params: {
    q?: string;
    parent?: string;
    limit?: number;
  }): Promise<ApiResponse<SkillNode[]>> {
    const q = query(params);
    return this.client.get<SkillNode[]>(apiPath`/api/skills${q}`);
  }

  /** Add a free-text skill, or get back the node it already is. */
  addCustom(data: {
    label: string;
    parentSlug?: string;
  }): Promise<ApiResponse<SkillNode>> {
    return this.client.post<SkillNode>(apiPath`/api/skills/custom`, data);
  }

  /** Members who list at least one of the skills, best match first. */
  matchMembers(
    slugs: string[],
    limit?: number,
  ): Promise<ApiResponse<SkillMemberMatch[]>> {
    const q = query({ slugs: slugs.join(","), limit });
    return this.client.get<SkillMemberMatch[]>(
      apiPath`/api/skills/members${q}`,
    );
  }
}
