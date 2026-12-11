import { z } from "zod";
import { TRPCError } from "@trpc/server";

import { createTRPCRouter, protectedProcedure } from "~/server/api/trpc";
import {
  AGENT_SCOPES,
  AgentTokenInputError,
  MAX_ACTIVE_AGENT_TOKENS_PER_USER,
  mintAgentToken,
} from "~/server/agent-tokens";
import { db } from "~/server/db";

const scopeSchema = z.enum(AGENT_SCOPES);

export const agentAccessRouter = createTRPCRouter({
  list: protectedProcedure.query(async ({ ctx }) => {
    const items = await db.agentToken.findMany({
      where: { userId: ctx.session.user.id },
      orderBy: { createdAt: "desc" },
      take: MAX_ACTIVE_AGENT_TOKENS_PER_USER * 2,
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
    return {
      items,
      availableScopes: AGENT_SCOPES,
    };
  }),

  mint: protectedProcedure
    .input(
      z.object({
        label: z.string().trim().min(1).max(120),
        scopes: z.array(scopeSchema).min(1).max(AGENT_SCOPES.length),
        expiresInDays: z.number().int().min(1).max(90).default(30),
      }),
    )
    .mutation(async ({ ctx, input }) => {
      try {
        return await mintAgentToken(db, {
          userId: ctx.session.user.id,
          label: input.label,
          scopes: input.scopes,
          expiresInDays: input.expiresInDays,
        });
      } catch (error) {
        if (error instanceof AgentTokenInputError) {
          throw new TRPCError({
            code: "BAD_REQUEST",
            message: error.message,
          });
        }
        throw new TRPCError({
          code: "INTERNAL_SERVER_ERROR",
          message: "Could not create agent credential.",
        });
      }
    }),

  revoke: protectedProcedure
    .input(z.object({ id: z.string().min(1).max(64) }))
    .mutation(async ({ ctx, input }) => {
      const updated = await db.agentToken.updateMany({
        where: {
          id: input.id,
          userId: ctx.session.user.id,
          revokedAt: null,
        },
        data: { revokedAt: new Date() },
      });
      if (updated.count === 0) {
        throw new TRPCError({
          code: "NOT_FOUND",
          message: "Agent token not found or already revoked.",
        });
      }
      return { revoked: true, id: input.id };
    }),
});
