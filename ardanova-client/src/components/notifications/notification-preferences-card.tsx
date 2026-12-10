"use client";

import { useEffect, useState } from "react";

import { Badge } from "~/components/ui/badge";
import { Button } from "~/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "~/components/ui/card";
import {
  registerPushServiceWorker,
  supportsWebPush,
} from "~/lib/notifications/web-push";

export interface NotificationPreferencesCardProps {
  emailConfigured: boolean;
  pushConfigured: boolean;
}

type PermissionState = "unsupported" | NotificationPermission;

export function NotificationPreferencesCard({
  emailConfigured,
  pushConfigured,
}: NotificationPreferencesCardProps) {
  const [standalone, setStandalone] = useState(false);
  const [pushSupported, setPushSupported] = useState(false);
  const [permission, setPermission] = useState<PermissionState>("unsupported");
  const [enablingPush, setEnablingPush] = useState(false);
  const [feedback, setFeedback] = useState<string | null>(null);

  useEffect(() => {
    const media = window.matchMedia?.("(display-mode: standalone)");
    setStandalone(Boolean(media?.matches));

    const supported = supportsWebPush();
    setPushSupported(supported);
    if (supported && typeof Notification !== "undefined") {
      setPermission(Notification.permission);
    } else {
      setPermission("unsupported");
    }
  }, []);

  async function handleEnablePush() {
    setFeedback(null);
    setEnablingPush(true);
    try {
      const result = await Notification.requestPermission();
      setPermission(result);
      if (result !== "granted") {
        setFeedback(
          "Browser permission was not granted. You can change this in browser settings.",
        );
        return;
      }
      await registerPushServiceWorker();
      setFeedback("Browser alert service registered on this device.");
    } catch {
      setFeedback("Could not enable browser alerts. Please try again.");
    } finally {
      setEnablingPush(false);
    }
  }

  const pushBadge = !pushConfigured
    ? { tone: "neutral" as const, label: "Pending setup" }
    : !pushSupported
      ? { tone: "neutral" as const, label: "Unsupported" }
      : permission === "granted"
        ? { tone: "success" as const, label: "Allowed" }
        : permission === "denied"
          ? { tone: "danger" as const, label: "Blocked" }
          : { tone: "neutral" as const, label: "Not enabled" };

  return (
    <Card>
      <CardHeader className="border-border border-b">
        <CardTitle className="font-mono text-base uppercase">
          Delivery channels
        </CardTitle>
      </CardHeader>
      <CardContent className="divide-border divide-y">
        <div className="flex flex-wrap items-center justify-between gap-4 py-4">
          <div className="min-w-0 flex-1 space-y-1">
            <p className="text-sm font-medium">Installed app</p>
            <p className="text-muted-foreground text-sm">
              {standalone
                ? "Running as an installed app on this device."
                : "Use your browser menu to install ArdaNova to your home screen."}
            </p>
          </div>
          <Badge tone={standalone ? "success" : "neutral"}>
            {standalone ? "Installed" : "Browser tab"}
          </Badge>
        </div>

        <div className="flex flex-wrap items-center justify-between gap-4 py-4">
          <div className="min-w-0 flex-1 space-y-1">
            <p className="text-sm font-medium">Browser push alerts</p>
            <p className="text-muted-foreground text-sm">
              {!pushConfigured
                ? "Pending server setup before push delivery is active."
                : permission === "denied"
                  ? "Blocked in your browser site settings."
                  : "Receive alerts when proposals, projects, or messages need attention."}
            </p>
          </div>
          <div className="flex flex-wrap items-center gap-2">
            <Badge tone={pushBadge.tone}>{pushBadge.label}</Badge>
            {pushConfigured && pushSupported && permission !== "granted" ? (
              <Button
                type="button"
                variant="outline"
                size="sm"
                onClick={handleEnablePush}
                disabled={enablingPush}
              >
                {enablingPush ? "Enabling..." : "Enable alerts"}
              </Button>
            ) : null}
          </div>
        </div>

        <div className="flex flex-wrap items-center justify-between gap-4 py-4">
          <div className="min-w-0 flex-1 space-y-1">
            <p className="text-sm font-medium">Email updates</p>
            <p className="text-muted-foreground text-sm">
              {emailConfigured
                ? "Account and funding email delivery is active."
                : "Not enabled on this environment."}
            </p>
          </div>
          <Badge tone={emailConfigured ? "success" : "neutral"}>
            {emailConfigured ? "Active" : "Not enabled"}
          </Badge>
        </div>

        {feedback ? (
          <p role="status" className="text-muted-foreground pt-4 text-sm">
            {feedback}
          </p>
        ) : null}
      </CardContent>
    </Card>
  );
}
