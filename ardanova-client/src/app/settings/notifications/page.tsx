import type { Metadata } from "next";

import { NotificationPreferencesCard } from "~/components/notifications/notification-preferences-card";
import { OutboundWebhooksCard } from "~/components/notifications/outbound-webhooks-card";
import { getNotificationChannelStatus } from "~/server/notifications/resend-email";
import { isWebhookCryptoConfigured } from "~/server/notifications/webhook-dispatcher";

export const metadata: Metadata = { title: "Notification settings" };
export const dynamic = "force-dynamic";

export default function NotificationsSettingsPage() {
  const status = getNotificationChannelStatus();
  const webhooksSupported = isWebhookCryptoConfigured();

  return (
    <div className="container mx-auto max-w-3xl space-y-8 py-8">
      <div className="border-border space-y-2 border-b-2 pb-6">
        <h1 className="font-mono text-2xl font-bold tracking-tight uppercase">
          Notifications
        </h1>
        <p className="text-muted-foreground text-sm">
          App installation, browser push alerts, email delivery, and outbound
          webhooks for your account.
        </p>
      </div>
      <NotificationPreferencesCard
        emailConfigured={status.emailConfigured}
        pushConfigured={status.pushConfigured}
        pushPublicKey={status.pushPublicKey}
      />
      <OutboundWebhooksCard webhooksSupported={webhooksSupported} />
    </div>
  );
}
