import crypto from "node:crypto";

import { z } from "zod";
import { TRPCError } from "@trpc/server";

import { apiClient } from "~/lib/api";
import { decodePushKey } from "~/lib/notifications/web-push";
import { createTRPCRouter, protectedProcedure } from "~/server/api/trpc";
import { db } from "~/server/db";
import { getNotificationChannelStatus } from "~/server/notifications/resend-email";
import { assertPublicHttpsDestination } from "~/server/notifications/ssrf-guard";
import { sendWebPushNotification } from "~/server/notifications/web-push-sender";
import {
  WEBHOOK_EVENT_CATALOG,
  decryptWebhookSecret,
  deliverWebhookRequest,
  encryptWebhookSecret,
  generateWebhookSigningSecret,
  isWebhookCryptoConfigured,
} from "~/server/notifications/webhook-dispatcher";

const TIME_HHMM_RE = /^([01]\d|2[0-3]):[0-5]\d$/;
const MAX_ACTIVE_WEBHOOKS_PER_USER = 20;
const MAX_WEBHOOK_ATTEMPTS = 5;

function isValidTimeZone(tz: string): boolean {
  try {
    Intl.DateTimeFormat(undefined, { timeZone: tz });
    return true;
  } catch {
    return false;
  }
}

const webhookEventSchema = z.enum(WEBHOOK_EVENT_CATALOG);

const preferenceInputSchema = z
  .object({
    emailEnabled: z.boolean(),
    pushEnabled: z.boolean(),
    quietStart: z
      .string()
      .regex(TIME_HHMM_RE, "Use HH:MM 24-hour format")
      .nullable(),
    quietEnd: z
      .string()
      .regex(TIME_HHMM_RE, "Use HH:MM 24-hour format")
      .nullable(),
    timezone: z
      .string()
      .min(1)
      .max(64)
      .refine(isValidTimeZone, "Invalid IANA time zone"),
  })
  .refine(
    (value) => (value.quietStart === null) === (value.quietEnd === null),
    { message: "Set both quiet hours start and end times, or clear both." },
  );

export const notificationRouter = createTRPCRouter({
  getAll: protectedProcedure
    .input(
      z.object({
        page: z.number().min(1).default(1),
        pageSize: z.number().min(1).max(100).default(20),
      }),
    )
    .query(async ({ input }) => {
      const response = await apiClient.notifications.getPaged(
        input.page,
        input.pageSize,
      );
      if (response.error) {
        throw new TRPCError({
          code: "INTERNAL_SERVER_ERROR",
          message: response.error,
        });
      }
      return (
        response.data ?? {
          items: [],
          page: input.page,
          pageSize: input.pageSize,
          totalCount: 0,
          totalPages: 0,
          hasNextPage: false,
          hasPreviousPage: false,
        }
      );
    }),

  getUnread: protectedProcedure.query(async () => {
    const response = await apiClient.notifications.getUnread();
    if (response.error) {
      throw new TRPCError({
        code: "INTERNAL_SERVER_ERROR",
        message: response.error,
      });
    }
    return response.data ?? [];
  }),

  getUnreadCount: protectedProcedure.query(async () => {
    const response = await apiClient.notifications.getSummary();
    if (response.error || !response.data) {
      throw new TRPCError({
        code: "INTERNAL_SERVER_ERROR",
        message: response.error ?? "Failed to load summary",
      });
    }
    return response.data.unreadCount;
  }),

  getSummary: protectedProcedure.query(async () => {
    const response = await apiClient.notifications.getSummary();
    if (response.error || !response.data) {
      throw new TRPCError({
        code: "INTERNAL_SERVER_ERROR",
        message: response.error ?? "Failed to load summary",
      });
    }
    return response.data;
  }),

  markAsRead: protectedProcedure
    .input(z.object({ id: z.string() }))
    .mutation(async ({ input }) => {
      const response = await apiClient.notifications.markAsRead(input.id);
      if (response.error || !response.data) {
        throw new TRPCError({
          code: "INTERNAL_SERVER_ERROR",
          message: response.error ?? "Failed to mark read",
        });
      }
      return response.data;
    }),

  /** Marks exactly these rows read (the bell's "Mark all read"); .NET has no batch route, so one POST per id. */
  markManyAsRead: protectedProcedure
    .input(
      z.object({ ids: z.array(z.string().min(1).max(128)).min(1).max(100) }),
    )
    .mutation(async ({ input }) => {
      const responses = await Promise.all(
        [...new Set(input.ids)].map((id) =>
          apiClient.notifications.markAsRead(id),
        ),
      );
      const failed = responses.find((response) => response.error);
      if (failed) {
        throw new TRPCError({
          code: "INTERNAL_SERVER_ERROR",
          message: failed.error ?? "Failed to mark read",
        });
      }
      return { marked: responses.length };
    }),

  markAllAsRead: protectedProcedure.mutation(async () => {
    const response = await apiClient.notifications.markAllAsRead();
    if (response.error) {
      throw new TRPCError({
        code: "INTERNAL_SERVER_ERROR",
        message: response.error,
      });
    }
    return response.data ?? { success: true };
  }),

  delete: protectedProcedure
    .input(z.object({ id: z.string() }))
    .mutation(async ({ input }) => {
      const response = await apiClient.notifications.delete(input.id);
      if (response.error) {
        throw new TRPCError({
          code: "INTERNAL_SERVER_ERROR",
          message: response.error,
        });
      }
      return { success: true };
    }),

  deleteAll: protectedProcedure.mutation(async () => {
    const response = await apiClient.notifications.deleteAll();
    if (response.error) {
      throw new TRPCError({
        code: "INTERNAL_SERVER_ERROR",
        message: response.error,
      });
    }
    return { success: true };
  }),

  getChannelSettings: protectedProcedure.query(async ({ ctx }) => {
    const userId = ctx.session.user.id;
    const status = getNotificationChannelStatus();
    const [preference, activePushDevices] = await Promise.all([
      db.notificationPreference.findUnique({ where: { userId } }),
      db.pushSubscription.count({ where: { userId, revokedAt: null } }),
    ]);

    return {
      userId,
      emailConfigured: status.emailConfigured,
      pushConfigured: status.pushConfigured,
      pushPublicKey: status.pushPublicKey,
      webhooksSupported: isWebhookCryptoConfigured(),
      activePushDevices,
      preferences: preference
        ? {
            emailEnabled: preference.emailEnabled,
            pushEnabled: preference.pushEnabled,
            quietStart: preference.quietStart,
            quietEnd: preference.quietEnd,
            timezone: preference.timezone,
          }
        : {
            emailEnabled: true,
            pushEnabled: true,
            quietStart: null,
            quietEnd: null,
            timezone: "UTC",
          },
    };
  }),

  updatePreferences: protectedProcedure
    .input(preferenceInputSchema)
    .mutation(async ({ ctx, input }) => {
      const userId = ctx.session.user.id;
      const saved = await db.notificationPreference.upsert({
        where: { userId },
        create: {
          userId,
          emailEnabled: input.emailEnabled,
          pushEnabled: input.pushEnabled,
          quietStart: input.quietStart,
          quietEnd: input.quietEnd,
          timezone: input.timezone,
        },
        update: {
          emailEnabled: input.emailEnabled,
          pushEnabled: input.pushEnabled,
          quietStart: input.quietStart,
          quietEnd: input.quietEnd,
          timezone: input.timezone,
        },
      });
      return {
        emailEnabled: saved.emailEnabled,
        pushEnabled: saved.pushEnabled,
        quietStart: saved.quietStart,
        quietEnd: saved.quietEnd,
        timezone: saved.timezone,
      };
    }),

  registerPushSubscription: protectedProcedure
    .input(
      z.object({
        endpoint: z.string().min(1).max(2048),
        p256dh: z.string().min(1).max(255),
        auth: z.string().min(1).max(255),
        userAgent: z.string().max(512).optional(),
      }),
    )
    .mutation(async ({ ctx, input }) => {
      try {
        await assertPublicHttpsDestination(input.endpoint, {
          enforcePushAllowlist: true,
        });
        decodePushKey(input.p256dh);
        const trimmedAuth = input.auth.trim();
        if (!/^[A-Za-z0-9_-]+={0,2}$/.test(trimmedAuth)) {
          throw new Error("Invalid auth key");
        }
        const authNormalized =
          trimmedAuth.replace(/-/g, "+").replace(/_/g, "/") +
          "=".repeat((4 - (trimmedAuth.length % 4)) % 4);
        if (Buffer.from(authNormalized, "base64").length !== 16) {
          throw new Error("Invalid auth key length");
        }
      } catch (failure) {
        throw new TRPCError({
          code: "BAD_REQUEST",
          message:
            failure instanceof Error
              ? failure.message
              : "Invalid push subscription.",
        });
      }

      const userId = ctx.session.user.id;
      const now = new Date();
      const record = await db.pushSubscription.upsert({
        where: { userId_endpoint: { userId, endpoint: input.endpoint.trim() } },
        create: {
          userId,
          endpoint: input.endpoint.trim(),
          p256dh: input.p256dh.trim(),
          auth: input.auth.trim(),
          userAgent: input.userAgent?.trim() || null,
          lastSeenAt: now,
        },
        update: {
          p256dh: input.p256dh.trim(),
          auth: input.auth.trim(),
          userAgent: input.userAgent?.trim() || null,
          lastSeenAt: now,
          lastFailedAt: null,
          revokedAt: null,
        },
      });
      return { id: record.id };
    }),

  unregisterPushSubscription: protectedProcedure
    .input(z.object({ endpoint: z.string().min(1).max(2048).optional() }))
    .mutation(async ({ ctx, input }) => {
      const userId = ctx.session.user.id;
      const now = new Date();
      const result = await db.pushSubscription.updateMany({
        where: input.endpoint
          ? { userId, endpoint: input.endpoint.trim(), revokedAt: null }
          : { userId, revokedAt: null },
        data: { revokedAt: now },
      });
      return { revoked: result.count };
    }),

  sendTestPush: protectedProcedure.mutation(async ({ ctx }) => {
    const userId = ctx.session.user.id;
    const status = getNotificationChannelStatus();
    if (!status.pushConfigured) {
      throw new TRPCError({
        code: "PRECONDITION_FAILED",
        message: "Browser push delivery is not configured on this server.",
      });
    }

    const subscriptions = await db.pushSubscription.findMany({
      where: { userId, revokedAt: null },
      orderBy: { lastSeenAt: "desc" },
      take: 10,
    });

    let delivered = 0;
    let revoked = 0;
    for (const sub of subscriptions) {
      const outcome = await sendWebPushNotification(
        { endpoint: sub.endpoint, p256dh: sub.p256dh, auth: sub.auth },
        {
          title: "ArdaNova test alert",
          body: "Browser push alerts are active on this device.",
          url: "/settings/notifications",
          tag: "ardanova-test",
        },
      );
      const now = new Date();
      if (outcome.ok) {
        delivered += 1;
        await db.pushSubscription.update({
          where: { id: sub.id },
          data: { lastSeenAt: now, lastFailedAt: null },
        });
      } else if (outcome.expired) {
        revoked += 1;
        await db.pushSubscription.update({
          where: { id: sub.id },
          data: { lastFailedAt: now, revokedAt: now },
        });
      } else {
        await db.pushSubscription.update({
          where: { id: sub.id },
          data: { lastFailedAt: now },
        });
      }
    }

    return {
      attempted: subscriptions.length,
      delivered,
      revoked,
    };
  }),

  listWebhooks: protectedProcedure.query(async ({ ctx }) => {
    const rows = await db.webhookSubscription.findMany({
      where: { ownerUserId: ctx.session.user.id },
      orderBy: { createdAt: "desc" },
      select: {
        id: true,
        scopeType: true,
        scopeId: true,
        targetUrl: true,
        secretPrefix: true,
        eventTypes: true,
        active: true,
        createdAt: true,
        updatedAt: true,
        webhookDeliveries: {
          orderBy: { createdAt: "desc" },
          take: 5,
          select: {
            id: true,
            eventType: true,
            status: true,
            attemptCount: true,
            lastHttpStatus: true,
            lastError: true,
            createdAt: true,
            deliveredAt: true,
          },
        },
      },
    });
    return rows;
  }),

  createWebhook: protectedProcedure
    .input(
      z.object({
        targetUrl: z.string().min(1).max(2048),
        eventTypes: z
          .array(webhookEventSchema)
          .min(1)
          .max(WEBHOOK_EVENT_CATALOG.length),
        scopeType: z.enum(["USER", "PROJECT"]).default("USER"),
        scopeId: z.string().min(1).max(128).optional(),
      }),
    )
    .mutation(async ({ ctx, input }) => {
      if (!isWebhookCryptoConfigured()) {
        throw new TRPCError({
          code: "PRECONDITION_FAILED",
          message:
            "Webhook secret encryption is not configured on this server.",
        });
      }
      const userId = ctx.session.user.id;
      const existingCount = await db.webhookSubscription.count({
        where: { ownerUserId: userId },
      });
      if (existingCount >= MAX_ACTIVE_WEBHOOKS_PER_USER) {
        throw new TRPCError({
          code: "BAD_REQUEST",
          message: `You can register at most ${MAX_ACTIVE_WEBHOOKS_PER_USER} webhooks.`,
        });
      }

      let scopeId = userId;
      if (input.scopeType === "PROJECT") {
        if (!input.scopeId) {
          throw new TRPCError({
            code: "BAD_REQUEST",
            message: "Choose a project for a project-scoped webhook.",
          });
        }
        const project = await db.project.findFirst({
          where: { id: input.scopeId, createdById: userId },
          select: { id: true },
        });
        if (!project) {
          throw new TRPCError({
            code: "FORBIDDEN",
            message: "Only a project owner can register project webhooks.",
          });
        }
        scopeId = project.id;
      }

      let cleanUrl: string;
      try {
        cleanUrl = (
          await assertPublicHttpsDestination(input.targetUrl)
        ).toString();
      } catch (failure) {
        throw new TRPCError({
          code: "BAD_REQUEST",
          message:
            failure instanceof Error
              ? failure.message
              : "Webhook URL failed safety checks.",
        });
      }

      const { secret, prefix } = generateWebhookSigningSecret();
      const signingSecretEnc = encryptWebhookSecret(secret, userId, scopeId);
      const uniqueEvents = [...new Set(input.eventTypes)];

      const created = await db.webhookSubscription.create({
        data: {
          ownerUserId: userId,
          scopeType: input.scopeType,
          scopeId,
          targetUrl: cleanUrl,
          signingSecretEnc,
          secretPrefix: prefix,
          eventTypes: uniqueEvents,
          active: true,
        },
        select: {
          id: true,
          scopeType: true,
          scopeId: true,
          targetUrl: true,
          secretPrefix: true,
          eventTypes: true,
          active: true,
          createdAt: true,
          updatedAt: true,
        },
      });

      return { webhook: created, signingSecret: secret };
    }),

  updateWebhook: protectedProcedure
    .input(
      z.object({
        id: z.string().min(1).max(128),
        active: z.boolean().optional(),
        eventTypes: z
          .array(webhookEventSchema)
          .min(1)
          .max(WEBHOOK_EVENT_CATALOG.length)
          .optional(),
      }),
    )
    .mutation(async ({ ctx, input }) => {
      const existing = await db.webhookSubscription.findFirst({
        where: { id: input.id, ownerUserId: ctx.session.user.id },
        select: { id: true },
      });
      if (!existing) {
        throw new TRPCError({
          code: "NOT_FOUND",
          message: "Webhook not found.",
        });
      }
      return db.webhookSubscription.update({
        where: { id: existing.id },
        data: {
          ...(input.active !== undefined ? { active: input.active } : {}),
          ...(input.eventTypes
            ? { eventTypes: [...new Set(input.eventTypes)] }
            : {}),
        },
        select: {
          id: true,
          scopeType: true,
          scopeId: true,
          targetUrl: true,
          secretPrefix: true,
          eventTypes: true,
          active: true,
          createdAt: true,
          updatedAt: true,
        },
      });
    }),

  rotateWebhookSecret: protectedProcedure
    .input(z.object({ id: z.string().min(1).max(128) }))
    .mutation(async ({ ctx, input }) => {
      if (!isWebhookCryptoConfigured()) {
        throw new TRPCError({
          code: "PRECONDITION_FAILED",
          message:
            "Webhook secret encryption is not configured on this server.",
        });
      }
      const existing = await db.webhookSubscription.findFirst({
        where: { id: input.id, ownerUserId: ctx.session.user.id },
        select: { id: true, ownerUserId: true, scopeId: true },
      });
      if (!existing) {
        throw new TRPCError({
          code: "NOT_FOUND",
          message: "Webhook not found.",
        });
      }
      const { secret, prefix } = generateWebhookSigningSecret();
      const signingSecretEnc = encryptWebhookSecret(
        secret,
        existing.ownerUserId,
        existing.scopeId,
      );
      await db.webhookSubscription.update({
        where: { id: existing.id },
        data: { signingSecretEnc, secretPrefix: prefix },
      });
      return { id: existing.id, secretPrefix: prefix, signingSecret: secret };
    }),

  deleteWebhook: protectedProcedure
    .input(z.object({ id: z.string().min(1).max(128) }))
    .mutation(async ({ ctx, input }) => {
      const deleted = await db.webhookSubscription.deleteMany({
        where: { id: input.id, ownerUserId: ctx.session.user.id },
      });
      if (deleted.count === 0) {
        throw new TRPCError({
          code: "NOT_FOUND",
          message: "Webhook not found.",
        });
      }
      return { deleted: true };
    }),

  sendTestWebhook: protectedProcedure
    .input(z.object({ id: z.string().min(1).max(128) }))
    .mutation(async ({ ctx, input }) => {
      const subscription = await db.webhookSubscription.findFirst({
        where: { id: input.id, ownerUserId: ctx.session.user.id },
      });
      if (!subscription) {
        throw new TRPCError({
          code: "NOT_FOUND",
          message: "Webhook not found.",
        });
      }

      const secret = decryptWebhookSecret(
        subscription.signingSecretEnc,
        subscription.ownerUserId,
        subscription.scopeId,
      );

      const eventId = `evt_${crypto.randomUUID()}`;
      const rawBody = JSON.stringify({
        id: eventId,
        type: "webhook.test",
        createdAt: new Date().toISOString(),
        data: {
          subscriptionId: subscription.id,
          scopeType: subscription.scopeType,
          scopeId: subscription.scopeId,
        },
      });

      const delivery = await db.webhookDelivery.create({
        data: {
          subscriptionId: subscription.id,
          eventId,
          eventType: "webhook.test",
          payloadJson: rawBody,
          attemptCount: 0,
          status: "PENDING",
        },
      });
      const outcome = await deliverWebhookRequest({
        targetUrl: subscription.targetUrl,
        signingSecret: secret,
        eventType: "webhook.test",
        eventId,
        deliveryId: delivery.id,
        rawBody,
      });

      await db.webhookDelivery.update({
        where: { id: delivery.id },
        data: {
          attemptCount: 1,
          status: outcome.ok ? "DELIVERED" : "FAILED",
          lastHttpStatus: outcome.ok
            ? outcome.status
            : (outcome.status ?? null),
          lastError: outcome.ok ? null : outcome.error,
          deliveredAt: outcome.ok ? new Date() : null,
          nextAttemptAt: outcome.ok ? null : new Date(Date.now() + 60_000),
        },
      });

      return {
        deliveryId: delivery.id,
        ok: outcome.ok,
        status: outcome.ok ? outcome.status : (outcome.status ?? null),
        error: outcome.ok ? null : outcome.error,
      };
    }),

  listWebhookDeliveries: protectedProcedure
    .input(z.object({ subscriptionId: z.string().min(1).max(128) }))
    .query(async ({ ctx, input }) => {
      const ownerCheck = await db.webhookSubscription.findFirst({
        where: { id: input.subscriptionId, ownerUserId: ctx.session.user.id },
        select: { id: true },
      });
      if (!ownerCheck) {
        throw new TRPCError({
          code: "NOT_FOUND",
          message: "Webhook not found.",
        });
      }
      return db.webhookDelivery.findMany({
        where: { subscriptionId: input.subscriptionId },
        orderBy: { createdAt: "desc" },
        take: 25,
        select: {
          id: true,
          eventId: true,
          eventType: true,
          attemptCount: true,
          status: true,
          lastHttpStatus: true,
          lastError: true,
          createdAt: true,
          deliveredAt: true,
        },
      });
    }),

  retryWebhookDelivery: protectedProcedure
    .input(z.object({ deliveryId: z.string().min(1).max(128) }))
    .mutation(async ({ ctx, input }) => {
      const delivery = await db.webhookDelivery.findFirst({
        where: {
          id: input.deliveryId,
          subscription: { ownerUserId: ctx.session.user.id },
        },
        include: { subscription: true },
      });
      if (!delivery) {
        throw new TRPCError({
          code: "NOT_FOUND",
          message: "Webhook delivery not found.",
        });
      }
      if (!delivery.subscription.active) {
        throw new TRPCError({
          code: "BAD_REQUEST",
          message: "Reactivate this webhook before retrying delivery.",
        });
      }
      if (delivery.status === "DELIVERED") {
        throw new TRPCError({
          code: "BAD_REQUEST",
          message: "This delivery has already succeeded.",
        });
      }

      const secret = decryptWebhookSecret(
        delivery.subscription.signingSecretEnc,
        delivery.subscription.ownerUserId,
        delivery.subscription.scopeId,
      );
      const outcome = await deliverWebhookRequest({
        targetUrl: delivery.subscription.targetUrl,
        signingSecret: secret,
        eventType: delivery.eventType,
        eventId: delivery.eventId,
        deliveryId: delivery.id,
        rawBody: delivery.payloadJson,
      });

      const nextAttempts = delivery.attemptCount + 1;
      const nextStatus = outcome.ok
        ? "DELIVERED"
        : nextAttempts >= MAX_WEBHOOK_ATTEMPTS
          ? "DEAD_LETTER"
          : "FAILED";

      await db.webhookDelivery.update({
        where: { id: delivery.id },
        data: {
          attemptCount: nextAttempts,
          status: nextStatus,
          lastHttpStatus: outcome.ok
            ? outcome.status
            : (outcome.status ?? null),
          lastError: outcome.ok ? null : outcome.error,
          deliveredAt: outcome.ok ? new Date() : null,
          nextAttemptAt:
            outcome.ok || nextStatus === "DEAD_LETTER"
              ? null
              : new Date(Date.now() + nextAttempts * 60_000),
        },
      });

      return {
        deliveryId: delivery.id,
        ok: outcome.ok,
        status: outcome.ok ? outcome.status : (outcome.status ?? null),
        error: outcome.ok ? null : outcome.error,
      };
    }),
});
