"use client";

import { useState, type FormEvent } from "react";
import {
  Copy,
  KeyRound,
  Pause,
  Play,
  RefreshCw,
  Send,
  Trash2,
} from "lucide-react";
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
import { api } from "~/trpc/react";

const SELECTABLE_EVENTS = [
  { id: "notification.created", label: "Account notifications" },
  { id: "proposal.created", label: "New governance proposals" },
  { id: "task.claimed", label: "Task assignments" },
  { id: "project.funded", label: "Project funding events" },
] as const;

type SelectableEventId = (typeof SELECTABLE_EVENTS)[number]["id"];

export interface OutboundWebhooksCardProps {
  webhooksSupported?: boolean;
}

export function OutboundWebhooksCard({
  webhooksSupported = true,
}: OutboundWebhooksCardProps) {
  const utils = api.useUtils();
  const [targetUrl, setTargetUrl] = useState("");
  const [selectedEvents, setSelectedEvents] = useState<SelectableEventId[]>([
    "notification.created",
  ]);
  const [revealedSecret, setRevealedSecret] = useState<{
    webhookId: string;
    secret: string;
  } | null>(null);
  const [expandedId, setExpandedId] = useState<string | null>(null);

  const webhooks = api.notification.listWebhooks.useQuery(undefined, {
    retry: false,
  });

  const invalidate = () => void utils.notification.listWebhooks.invalidate();

  const createWebhook = api.notification.createWebhook.useMutation({
    onSuccess: (res) => {
      setTargetUrl("");
      setRevealedSecret({
        webhookId: res.webhook.id,
        secret: res.signingSecret,
      });
      toast.success("Webhook endpoint registered.");
      invalidate();
    },
    onError: (err) => {
      toast.error(describeMutationError(err, "register this webhook"));
    },
  });

  const updateWebhook = api.notification.updateWebhook.useMutation({
    onSuccess: () => {
      invalidate();
    },
    onError: (err) => {
      toast.error(describeMutationError(err, "update this webhook"));
    },
  });

  const rotateSecret = api.notification.rotateWebhookSecret.useMutation({
    onSuccess: (res) => {
      setRevealedSecret({
        webhookId: res.id,
        secret: res.signingSecret,
      });
      toast.success("Signing secret rotated.");
      invalidate();
    },
    onError: (err) => {
      toast.error(describeMutationError(err, "rotate this signing secret"));
    },
  });

  const deleteWebhook = api.notification.deleteWebhook.useMutation({
    onSuccess: (_res, vars) => {
      if (revealedSecret?.webhookId === vars.id) {
        setRevealedSecret(null);
      }
      toast.success("Webhook removed.");
      invalidate();
    },
    onError: (err) => {
      toast.error(describeMutationError(err, "remove this webhook"));
    },
  });

  const testWebhook = api.notification.sendTestWebhook.useMutation({
    onSuccess: (res) => {
      if (res.ok) {
        toast.success(`Test delivery succeeded (HTTP ${res.status}).`);
      } else {
        toast.error(
          res.error ?? "Test delivery was rejected by the destination.",
        );
      }
      invalidate();
    },
    onError: (err) => {
      toast.error(describeMutationError(err, "send a test webhook"));
    },
  });

  const retryDelivery = api.notification.retryWebhookDelivery.useMutation({
    onSuccess: (res) => {
      if (res.ok) {
        toast.success(`Retry succeeded (HTTP ${res.status}).`);
      } else {
        toast.error(res.error ?? "Retry attempt failed.");
      }
      invalidate();
    },
    onError: (err) => {
      toast.error(describeMutationError(err, "retry this delivery"));
    },
  });

  function toggleEvent(eventId: SelectableEventId) {
    setSelectedEvents((current) =>
      current.includes(eventId)
        ? current.filter((item) => item !== eventId)
        : [...current, eventId],
    );
  }

  function handleSubmit(event: FormEvent) {
    event.preventDefault();
    if (!targetUrl.trim() || selectedEvents.length === 0) return;
    createWebhook.mutate({
      targetUrl: targetUrl.trim(),
      eventTypes: selectedEvents,
      scopeType: "USER",
    });
  }

  async function copySecret(secret: string) {
    try {
      await navigator.clipboard.writeText(secret);
      toast.success("Signing secret copied.");
    } catch {
      toast.error("Select and copy the signing secret manually.");
    }
  }

  return (
    <Card>
      <CardHeader className="border-border border-b">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <CardTitle className="font-mono text-base uppercase">
            Outbound webhooks
          </CardTitle>
          <Badge tone={webhooksSupported ? "success" : "neutral"}>
            {webhooksSupported ? "HMAC-SHA256" : "Pending setup"}
          </Badge>
        </div>
      </CardHeader>
      <CardContent className="space-y-6 pt-5">
        <form onSubmit={handleSubmit} className="space-y-4">
          <div className="space-y-1.5">
            <Label htmlFor="webhook-target-url">Destination HTTPS URL</Label>
            <div className="flex flex-wrap gap-2">
              <Input
                id="webhook-target-url"
                type="url"
                required
                placeholder="https://hooks.example.com/ardanova"
                value={targetUrl}
                onChange={(event) => setTargetUrl(event.target.value)}
                className="w-full min-w-0 sm:w-auto sm:flex-1"
                disabled={!webhooksSupported || createWebhook.isPending}
              />
              <Button
                type="submit"
                size="sm"
                disabled={
                  !webhooksSupported ||
                  createWebhook.isPending ||
                  !targetUrl.trim() ||
                  selectedEvents.length === 0
                }
              >
                {createWebhook.isPending ? "Saving..." : "Add endpoint"}
              </Button>
            </div>
          </div>

          <fieldset className="space-y-2">
            <legend className="text-sm font-medium">Subscribed events</legend>
            <div className="grid gap-2 sm:grid-cols-2">
              {SELECTABLE_EVENTS.map((item) => (
                <label
                  key={item.id}
                  className="flex items-center gap-2 text-sm"
                >
                  <Checkbox
                    checked={selectedEvents.includes(item.id)}
                    onCheckedChange={() => toggleEvent(item.id)}
                    disabled={!webhooksSupported}
                  />
                  <span>{item.label}</span>
                </label>
              ))}
            </div>
          </fieldset>
        </form>

        {revealedSecret ? (
          <div
            role="status"
            className="border-primary/40 bg-muted/50 space-y-2 border-2 p-4"
          >
            <p className="text-sm font-medium">
              Copy your signing secret now — it will not be shown again.
            </p>
            <div className="flex flex-wrap items-center gap-2">
              <code className="bg-background border-border min-w-0 flex-1 overflow-x-auto border px-2.5 py-1.5 font-mono text-xs">
                {revealedSecret.secret}
              </code>
              <Button
                type="button"
                variant="outline"
                size="sm"
                onClick={() => void copySecret(revealedSecret.secret)}
              >
                <Copy className="mr-1.5 size-3.5" aria-hidden />
                Copy
              </Button>
            </div>
            <p className="text-muted-foreground text-xs">
              Verify requests using header <code>X-ArdaNova-Signature</code> (
              <code>t=&lt;unix&gt;,v1=&lt;hmac-sha256(t.body)&gt;</code>).
            </p>
          </div>
        ) : null}

        {webhooks.isLoading ? (
          <p role="status" className="text-muted-foreground text-sm">
            Loading outbound webhooks...
          </p>
        ) : null}

        {webhooks.isError ? (
          <div
            role="status"
            className="flex flex-wrap items-center justify-between gap-3 text-sm"
          >
            <p className="text-destructive">
              {describeQueryError(webhooks.error).explanation}
            </p>
            <Button
              type="button"
              variant="outline"
              size="sm"
              onClick={() => void webhooks.refetch()}
            >
              Try again
            </Button>
          </div>
        ) : null}

        {webhooks.data && webhooks.data.length === 0 ? (
          <p className="text-muted-foreground text-sm">
            No outbound webhook endpoints registered yet.
          </p>
        ) : null}

        {webhooks.data && webhooks.data.length > 0 ? (
          <ul className="divide-border divide-y border-t">
            {webhooks.data.map((hook) => {
              const isExpanded = expandedId === hook.id;
              return (
                <li key={hook.id} className="space-y-3 py-4">
                  <div className="flex flex-wrap items-start justify-between gap-3">
                    <div className="min-w-0 flex-1 space-y-1">
                      <div className="flex flex-wrap items-center gap-2">
                        <span className="truncate font-mono text-sm font-medium">
                          {hook.targetUrl}
                        </span>
                        <Badge tone={hook.active ? "success" : "neutral"}>
                          {hook.active ? "Active" : "Paused"}
                        </Badge>
                      </div>
                      <p className="text-muted-foreground font-mono text-xs">
                        Secret {hook.secretPrefix}… · Events:{" "}
                        {hook.eventTypes.join(", ")}
                      </p>
                    </div>
                    <div className="flex flex-wrap items-center gap-1.5">
                      <Button
                        type="button"
                        variant="outline"
                        size="sm"
                        disabled={testWebhook.isPending}
                        onClick={() => testWebhook.mutate({ id: hook.id })}
                      >
                        <Send className="mr-1 size-3.5" aria-hidden />
                        Send test
                      </Button>
                      <Button
                        type="button"
                        variant="outline"
                        size="sm"
                        disabled={updateWebhook.isPending}
                        onClick={() =>
                          updateWebhook.mutate({
                            id: hook.id,
                            active: !hook.active,
                          })
                        }
                      >
                        {hook.active ? (
                          <>
                            <Pause className="mr-1 size-3.5" aria-hidden />
                            Pause
                          </>
                        ) : (
                          <>
                            <Play className="mr-1 size-3.5" aria-hidden />
                            Resume
                          </>
                        )}
                      </Button>
                      <Button
                        type="button"
                        variant="outline"
                        size="sm"
                        disabled={rotateSecret.isPending}
                        onClick={() => rotateSecret.mutate({ id: hook.id })}
                      >
                        <KeyRound className="mr-1 size-3.5" aria-hidden />
                        Rotate secret
                      </Button>
                      <Button
                        type="button"
                        variant="outline"
                        size="sm"
                        disabled={deleteWebhook.isPending}
                        onClick={() => deleteWebhook.mutate({ id: hook.id })}
                      >
                        <Trash2 className="mr-1 size-3.5" aria-hidden />
                        Remove
                      </Button>
                    </div>
                  </div>

                  {hook.webhookDeliveries.length > 0 ? (
                    <div className="space-y-2">
                      <button
                        type="button"
                        aria-expanded={isExpanded}
                        onClick={() =>
                          setExpandedId(isExpanded ? null : hook.id)
                        }
                        className="text-muted-foreground hover:text-foreground text-xs font-medium underline underline-offset-4"
                      >
                        {isExpanded
                          ? "Hide recent deliveries"
                          : `Show recent deliveries (${hook.webhookDeliveries.length})`}
                      </button>
                      {isExpanded ? (
                        <ul className="bg-muted/30 divide-border divide-y border text-xs">
                          {hook.webhookDeliveries.map((delivery) => (
                            <li
                              key={delivery.id}
                              className="flex flex-wrap items-center justify-between gap-2 px-3 py-2"
                            >
                              <div className="min-w-0 space-y-0.5">
                                <span className="font-mono font-medium">
                                  {delivery.eventType}
                                </span>{" "}
                                <Badge
                                  tone={
                                    delivery.status === "DELIVERED"
                                      ? "success"
                                      : "danger"
                                  }
                                >
                                  {delivery.status}
                                  {delivery.lastHttpStatus
                                    ? ` · ${delivery.lastHttpStatus}`
                                    : ""}
                                </Badge>
                                {delivery.lastError ? (
                                  <p className="text-muted-foreground truncate">
                                    {delivery.lastError}
                                  </p>
                                ) : null}
                              </div>
                              {delivery.status !== "DELIVERED" ? (
                                <Button
                                  type="button"
                                  variant="outline"
                                  size="sm"
                                  disabled={retryDelivery.isPending}
                                  onClick={() =>
                                    retryDelivery.mutate({
                                      deliveryId: delivery.id,
                                    })
                                  }
                                >
                                  <RefreshCw
                                    className="mr-1 size-3"
                                    aria-hidden
                                  />
                                  Retry
                                </Button>
                              ) : null}
                            </li>
                          ))}
                        </ul>
                      ) : null}
                    </div>
                  ) : null}
                </li>
              );
            })}
          </ul>
        ) : null}
      </CardContent>
    </Card>
  );
}
