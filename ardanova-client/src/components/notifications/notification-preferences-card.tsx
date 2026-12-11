"use client";

import { useEffect, useState } from "react";
import { toast } from "sonner";

import { Badge } from "~/components/ui/badge";
import { Button } from "~/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "~/components/ui/card";
import { Checkbox } from "~/components/ui/checkbox";
import { Input } from "~/components/ui/input";
import { Label } from "~/components/ui/label";
import {
  describeMutationError,
  describeQueryError,
} from "~/components/ui/query-error-copy";
import {
  clearBrowserPush,
  enrollBrowserPush,
  getCurrentPushSubscription,
  getDevicePushSubscription,
  reconcilePushOwner,
  registerPushServiceWorker,
  serializePushSubscription,
  supportsWebPush,
} from "~/lib/notifications/web-push";
import { api } from "~/trpc/react";

export interface NotificationPreferencesCardProps {
  emailConfigured: boolean;
  pushConfigured: boolean;
  pushPublicKey?: string | null;
}

type PermissionState = "unsupported" | NotificationPermission;

export function NotificationPreferencesCard({
  emailConfigured: initialEmailConfigured,
  pushConfigured: initialPushConfigured,
  pushPublicKey: initialPushPublicKey = null,
}: NotificationPreferencesCardProps) {
  const utils = api.useUtils();
  const [standalone, setStandalone] = useState(false);
  const [pushSupported, setPushSupported] = useState(false);
  const [permission, setPermission] = useState<PermissionState>("unsupported");
  const [deviceSubscribed, setDeviceSubscribed] = useState(false);
  const [enablingPush, setEnablingPush] = useState(false);
  const [feedback, setFeedback] = useState<string | null>(null);

  const settings = api.notification.getChannelSettings.useQuery(undefined, {
    retry: false,
  });

  const emailConfigured =
    settings.data?.emailConfigured ?? initialEmailConfigured;
  const pushConfigured = settings.data?.pushConfigured ?? initialPushConfigured;
  const pushPublicKey = settings.data?.pushPublicKey ?? initialPushPublicKey;
  const activeDevices = settings.data?.activePushDevices ?? 0;
  const userId = settings.data?.userId ?? null;
  const serverPrefs = settings.data?.preferences;

  const [emailEnabled, setEmailEnabled] = useState(true);
  const [pushEnabled, setPushEnabled] = useState(true);
  const [quietStart, setQuietStart] = useState("");
  const [quietEnd, setQuietEnd] = useState("");
  const [timezone, setTimezone] = useState("UTC");
  const [prefsSeededKey, setPrefsSeededKey] = useState<string | null>(null);

  if (serverPrefs && prefsSeededKey !== (userId ?? "default")) {
    setPrefsSeededKey(userId ?? "default");
    setEmailEnabled(serverPrefs.emailEnabled);
    setPushEnabled(serverPrefs.pushEnabled);
    setQuietStart(serverPrefs.quietStart ?? "");
    setQuietEnd(serverPrefs.quietEnd ?? "");
    setTimezone(serverPrefs.timezone);
  }

  useEffect(() => {
    let active = true;
    const media = window.matchMedia?.("(display-mode: standalone)");
    setStandalone(Boolean(media?.matches));

    const supported = supportsWebPush();
    setPushSupported(supported);
    if (supported && typeof Notification !== "undefined") {
      setPermission(Notification.permission);
    } else {
      setPermission("unsupported");
    }

    if (supported && userId) {
      void reconcilePushOwner(userId)
        .then(() => getCurrentPushSubscription(userId))
        .then((sub) => {
          if (active) setDeviceSubscribed(Boolean(sub));
        })
        .catch(() => {
          if (active) setDeviceSubscribed(false);
        });
    } else {
      setDeviceSubscribed(false);
    }

    return () => {
      active = false;
    };
  }, [userId]);

  const registerSub = api.notification.registerPushSubscription.useMutation({
    onSuccess: () => void utils.notification.getChannelSettings.invalidate(),
    onError: (err) => {
      toast.error(describeMutationError(err, "save this device subscription"));
    },
  });

  const unregisterSub = api.notification.unregisterPushSubscription.useMutation(
    {
      onSuccess: () => void utils.notification.getChannelSettings.invalidate(),
      onError: (err) => {
        toast.error(
          describeMutationError(err, "remove this device subscription"),
        );
      },
    },
  );

  const testPush = api.notification.sendTestPush.useMutation({
    onSuccess: (res) => {
      setFeedback(
        res.delivered > 0
          ? `Delivered test alert to ${res.delivered} device${res.delivered === 1 ? "" : "s"}.`
          : "No active push devices accepted the test alert.",
      );
      void utils.notification.getChannelSettings.invalidate();
    },
    onError: (err) => {
      toast.error(describeMutationError(err, "send a test push alert"));
    },
  });

  const savePrefs = api.notification.updatePreferences.useMutation({
    onSuccess: () => {
      setFeedback("Notification preferences saved.");
      void utils.notification.getChannelSettings.invalidate();
    },
    onError: (err) => {
      toast.error(describeMutationError(err, "save notification preferences"));
    },
  });

  async function handleEnablePush() {
    setFeedback(null);
    setEnablingPush(true);
    try {
      if (userId && pushPublicKey) {
        const sub = await enrollBrowserPush(userId, pushPublicKey);
        const serialized = serializePushSubscription(sub);
        try {
          await registerSub.mutateAsync({
            ...serialized,
            userAgent: navigator.userAgent.slice(0, 500),
          });
        } catch (err) {
          // Keep local browser state consistent with server records if registration fails.
          await clearBrowserPush().catch(() => undefined);
          throw err;
        }
        setPermission("granted");
        setDeviceSubscribed(true);
        setFeedback("Browser push alerts enabled on this device.");
        return;
      }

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
      if (typeof Notification !== "undefined") {
        setPermission(Notification.permission);
      }
      setFeedback("Could not enable browser alerts. Please try again.");
    } finally {
      setEnablingPush(false);
    }
  }

  async function handleDisablePush() {
    setFeedback(null);
    setEnablingPush(true);
    try {
      const sub = await getDevicePushSubscription().catch(() => null);
      if (sub?.endpoint) {
        await unregisterSub.mutateAsync({ endpoint: sub.endpoint });
      }
      await clearBrowserPush();
      setDeviceSubscribed(false);
      setFeedback(
        sub?.endpoint
          ? "Browser push alerts disabled on this device."
          : "No active push subscription was found on this device.",
      );
    } catch {
      setFeedback("Could not disable browser alerts. Please try again.");
    } finally {
      setEnablingPush(false);
    }
  }

  function handleSavePreferences() {
    setFeedback(null);
    savePrefs.mutate({
      emailEnabled,
      pushEnabled,
      quietStart: quietStart.trim() || null,
      quietEnd: quietEnd.trim() || null,
      timezone: timezone.trim() || "UTC",
    });
  }

  const pushBadge = !pushConfigured
    ? { tone: "neutral" as const, label: "Pending setup" }
    : !pushSupported
      ? { tone: "neutral" as const, label: "Unsupported" }
      : permission === "denied"
        ? { tone: "danger" as const, label: "Blocked" }
        : deviceSubscribed
          ? { tone: "success" as const, label: "Active on device" }
          : permission === "granted"
            ? { tone: "success" as const, label: "Allowed" }
            : { tone: "neutral" as const, label: "Not enabled" };

  return (
    <Card>
      <CardHeader className="border-border border-b">
        <CardTitle className="font-mono text-base uppercase">
          Delivery channels
        </CardTitle>
      </CardHeader>
      <CardContent className="divide-border divide-y">
        {settings.isLoading ? (
          <p role="status" className="text-muted-foreground py-3 text-sm">
            Loading notification preferences...
          </p>
        ) : null}

        {settings.isError ? (
          <div
            role="status"
            className="flex flex-wrap items-center justify-between gap-3 py-3 text-sm"
          >
            <p className="text-destructive">
              {describeQueryError(settings.error).explanation}
            </p>
            <Button
              type="button"
              variant="outline"
              size="sm"
              onClick={() => void settings.refetch()}
            >
              Try again
            </Button>
          </div>
        ) : null}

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

        <div className="space-y-3 py-4">
          <div className="flex flex-wrap items-center justify-between gap-4">
            <div className="min-w-0 flex-1 space-y-1">
              <p className="text-sm font-medium">Browser push alerts</p>
              <p className="text-muted-foreground text-sm">
                {!pushConfigured
                  ? "Pending server setup before push delivery is active."
                  : permission === "denied"
                    ? "Blocked in your browser site settings."
                    : activeDevices > 0
                      ? `${activeDevices} active push device${activeDevices === 1 ? "" : "s"} registered on your account.`
                      : "Receive alerts when proposals, projects, or messages need attention."}
              </p>
            </div>
            <div className="flex flex-wrap items-center gap-2">
              <Badge tone={pushBadge.tone}>{pushBadge.label}</Badge>
              {pushConfigured && pushSupported && !deviceSubscribed ? (
                <Button
                  type="button"
                  variant="outline"
                  size="sm"
                  onClick={() => void handleEnablePush()}
                  disabled={enablingPush}
                >
                  {enablingPush ? "Enabling..." : "Enable alerts"}
                </Button>
              ) : null}
              {pushConfigured && pushSupported && deviceSubscribed ? (
                <>
                  <Button
                    type="button"
                    variant="outline"
                    size="sm"
                    onClick={() => testPush.mutate()}
                    disabled={testPush.isPending || enablingPush}
                  >
                    {testPush.isPending ? "Sending..." : "Send test alert"}
                  </Button>
                  <Button
                    type="button"
                    variant="outline"
                    size="sm"
                    onClick={() => void handleDisablePush()}
                    disabled={enablingPush}
                  >
                    Disable on this device
                  </Button>
                </>
              ) : null}
            </div>
          </div>
          {serverPrefs ? (
            <label className="flex items-center gap-2.5 text-sm">
              <Checkbox
                checked={pushEnabled}
                onCheckedChange={(checked) => setPushEnabled(checked === true)}
              />
              <span>Deliver account activity via browser push</span>
            </label>
          ) : null}
        </div>

        <div className="space-y-3 py-4">
          <div className="flex flex-wrap items-center justify-between gap-4">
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
          {serverPrefs ? (
            <label className="flex items-center gap-2.5 text-sm">
              <Checkbox
                checked={emailEnabled}
                onCheckedChange={(checked) => setEmailEnabled(checked === true)}
              />
              <span>Deliver notifications to my verified email</span>
            </label>
          ) : null}
        </div>

        {serverPrefs ? (
          <>
            <div className="space-y-4 py-4">
              <div className="space-y-1">
                <p className="text-sm font-medium">Quiet hours</p>
                <p className="text-muted-foreground text-sm">
                  Hold external email and push alerts during your quiet window.
                </p>
              </div>
              <div className="grid gap-3 sm:grid-cols-3">
                <div className="space-y-1.5">
                  <Label htmlFor="notif-quiet-start">Start (24h)</Label>
                  <Input
                    id="notif-quiet-start"
                    type="time"
                    value={quietStart}
                    onChange={(event) => setQuietStart(event.target.value)}
                  />
                </div>
                <div className="space-y-1.5">
                  <Label htmlFor="notif-quiet-end">End (24h)</Label>
                  <Input
                    id="notif-quiet-end"
                    type="time"
                    value={quietEnd}
                    onChange={(event) => setQuietEnd(event.target.value)}
                  />
                </div>
                <div className="space-y-1.5">
                  <Label htmlFor="notif-timezone">Time zone</Label>
                  <div className="flex gap-2">
                    <Input
                      id="notif-timezone"
                      value={timezone}
                      onChange={(event) => setTimezone(event.target.value)}
                      placeholder="UTC"
                    />
                    <Button
                      type="button"
                      variant="outline"
                      size="sm"
                      onClick={() =>
                        setTimezone(
                          Intl.DateTimeFormat().resolvedOptions().timeZone ||
                            "UTC",
                        )
                      }
                    >
                      Device TZ
                    </Button>
                  </div>
                </div>
              </div>
            </div>
            <div className="flex items-center justify-end pt-4">
              <Button
                type="button"
                size="sm"
                onClick={handleSavePreferences}
                disabled={savePrefs.isPending}
              >
                {savePrefs.isPending ? "Saving..." : "Save preferences"}
              </Button>
            </div>
          </>
        ) : null}

        {feedback ? (
          <p role="status" className="text-muted-foreground pt-4 text-sm">
            {feedback}
          </p>
        ) : null}
      </CardContent>
    </Card>
  );
}
