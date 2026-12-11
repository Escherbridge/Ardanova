-- Scoped AgentToken credentials for external MCP clients and AI agent login.
-- Additive migration: creates AgentToken table with FK to "User" and indexes;
-- no existing tables or columns are modified.
-- Safe beside the running backend until Wave 83B maps this model in EF Core.

SET LOCAL lock_timeout = '5s';

CREATE TABLE IF NOT EXISTS "AgentToken" (
  "id" TEXT NOT NULL,
  "userId" TEXT NOT NULL,
  "label" VARCHAR(120) NOT NULL,
  "tokenHash" VARCHAR(64) NOT NULL,
  "tokenPrefix" VARCHAR(16) NOT NULL,
  "scopes" TEXT[] NOT NULL DEFAULT ARRAY[]::TEXT[],
  "expiresAt" TIMESTAMP(3) NOT NULL,
  "lastUsedAt" TIMESTAMP(3),
  "revokedAt" TIMESTAMP(3),
  "createdAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,

  CONSTRAINT "AgentToken_pkey" PRIMARY KEY ("id"),
  CONSTRAINT "AgentToken_userId_fkey" FOREIGN KEY ("userId") REFERENCES "User"("id") ON DELETE CASCADE ON UPDATE CASCADE
);

CREATE UNIQUE INDEX IF NOT EXISTS "AgentToken_tokenHash_key" ON "AgentToken"("tokenHash");
CREATE INDEX IF NOT EXISTS "AgentToken_userId_revokedAt_idx" ON "AgentToken"("userId", "revokedAt");
CREATE INDEX IF NOT EXISTS "AgentToken_expiresAt_idx" ON "AgentToken"("expiresAt");
