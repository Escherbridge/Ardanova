import "server-only";

import crypto from "node:crypto";
import type { PrismaClient } from "@prisma/client";

import { AGENT_SCOPES, type AgentScope } from "~/lib/agent-scopes";

export { AGENT_SCOPES, type AgentScope };

export const MAX_ACTIVE_AGENT_TOKENS_PER_USER = 20;
const TOKEN_PREFIX = "ard_agent_";

export class AgentTokenInputError extends Error {
  constructor(message: string) {
    super(message);
    this.name = "AgentTokenInputError";
  }
}

export function hashAgentToken(rawToken: string): string {
  return crypto.createHash("sha256").update(rawToken, "utf8").digest("hex");
}

export function generateRawAgentToken(): string {
  return `${TOKEN_PREFIX}${crypto.randomBytes(32).toString("base64url")}`;
}

export function extractBearerToken(
  authorizationHeader: string | null | undefined,
): string | null {
  if (!authorizationHeader) return null;
  const match = /^Bearer\s+([^\s]+)$/i.exec(authorizationHeader.trim());
  if (!match?.[1]) return null;
  const candidate = match[1].trim();
  if (!candidate.startsWith(TOKEN_PREFIX) || candidate.length < 32) {
    return null;
  }
  return candidate;
}

export async function mintAgentToken(
  db: PrismaClient,
  input: {
    userId: string;
    label: string;
    scopes: readonly string[];
    expiresInDays: number;
  },
) {
  const cleanLabel = input.label.trim();
  if (!cleanLabel || cleanLabel.length > 120) {
    throw new AgentTokenInputError(
      "Label must be between 1 and 120 characters.",
    );
  }

  const allowedSet = new Set<string>(AGENT_SCOPES);
  const uniqueScopes = [...new Set(input.scopes)].filter((s) =>
    allowedSet.has(s),
  );
  if (uniqueScopes.length === 0) {
    throw new AgentTokenInputError("Select at least one valid scope.");
  }

  const rawDays = Number.isFinite(input.expiresInDays)
    ? input.expiresInDays
    : 30;
  const days = Math.min(90, Math.max(1, Math.trunc(rawDays)));
  const now = new Date();
  const activeCount = await db.agentToken.count({
    where: {
      userId: input.userId,
      revokedAt: null,
      expiresAt: { gt: now },
    },
  });
  if (activeCount >= MAX_ACTIVE_AGENT_TOKENS_PER_USER) {
    throw new AgentTokenInputError(
      `Maximum ${MAX_ACTIVE_AGENT_TOKENS_PER_USER} active agent credentials allowed per account. Revoke an unused credential first.`,
    );
  }

  const rawToken = generateRawAgentToken();
  const tokenHash = hashAgentToken(rawToken);
  const tokenPrefix = rawToken.slice(0, 14);
  const expiresAt = new Date(now.getTime() + days * 24 * 60 * 60 * 1000);

  const token = await db.agentToken.create({
    data: {
      userId: input.userId,
      label: cleanLabel,
      tokenHash,
      tokenPrefix,
      scopes: uniqueScopes,
      expiresAt,
    },
    select: {
      id: true,
      label: true,
      tokenPrefix: true,
      scopes: true,
      expiresAt: true,
      lastUsedAt: true,
      revokedAt: true,
      createdAt: true,
    },
  });

  return { token, rawToken };
}

export interface AuthenticatedAgentContext {
  tokenId: string;
  userId: string;
  scopes: string[];
}

export async function authenticateAgentToken(
  db: PrismaClient,
  authorizationHeader: string | null | undefined,
  options: { touchLastUsed?: boolean; now?: Date } = {},
): Promise<AuthenticatedAgentContext | null> {
  const rawToken = extractBearerToken(authorizationHeader);
  if (!rawToken) return null;

  const tokenHash = hashAgentToken(rawToken);
  const now = options.now ?? new Date();
  const record = await db.agentToken.findUnique({
    where: { tokenHash },
    select: {
      id: true,
      userId: true,
      scopes: true,
      expiresAt: true,
      revokedAt: true,
    },
  });

  if (!record || record.revokedAt !== null || record.expiresAt <= now) {
    return null;
  }

  if (options.touchLastUsed !== false) {
    void db.agentToken
      .update({
        where: { id: record.id },
        data: { lastUsedAt: now },
      })
      .catch(() => undefined);
  }

  return {
    tokenId: record.id,
    userId: record.userId,
    scopes: record.scopes,
  };
}
