"use client";

import { safeExternalUrl } from "~/lib/utils";
import { useMemo, type ReactNode } from "react";
import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { useSession } from "next-auth/react";
import { ArrowLeft, CalendarDays, Link2, MapPin, Users } from "lucide-react";
import { toast } from "sonner";

import { ShareToFeedButton } from "~/components/feed/post-to-feed";
import { Button } from "~/components/ui/button";
import { DeleteObjectControl } from "~/components/ui/delete-object-control";
import { describeMutationError } from "~/components/ui/query-error-copy";
import { PageFrame } from "~/components/ui/page-frame";
import { PageHeader } from "~/components/ui/page-header";
import { QueryRegion } from "~/components/ui/query-region";
import { StateBadge } from "~/components/ui/state-badge";
import type { Event as ApiEvent } from "~/lib/api/ardanova/endpoints/events";
import {
  EVENT_STATE_LABEL,
  EVENT_STATE_TONE,
  eventStateAt,
} from "~/lib/events/event-state";
import { formatEventRange } from "~/lib/events/event-time";
import { feedRoutes } from "~/lib/feed/routes";
import { humanizeCode } from "~/lib/taxonomy/labels";
import { api } from "~/trpc/react";

/** The host as the read may carry it; the list page reads the same extra field. */
type HostedEvent = ApiEvent & {
  organizer?: { name?: string | null } | null;
};

/** One event: when, where, who hosts, how many are coming, and the RSVP. See ../AGENTS.md. */
export default function EventDetailPage() {
  const params = useParams<{ id: string }>();
  const eventId = params.id;
  const { data: session } = useSession();
  const userId = session?.user?.id;
  const utils = api.useUtils();

  const eventQuery = api.event.getById.useQuery(
    { id: eventId },
    { retry: false },
  );
  const event = eventQuery.data;
  const attendeesQuery = api.event.getAttendees.useQuery(
    { eventId: event?.id ?? eventId },
    { enabled: Boolean(event) },
  );
  const registeredQuery = api.event.getRegisteredEvents.useQuery(undefined, {
    enabled: Boolean(userId),
  });

  const refresh = () => {
    void utils.event.getAttendees.invalidate();
    void utils.event.getRegisteredEvents.invalidate();
    void utils.event.getById.invalidate();
  };
  const register = api.event.register.useMutation({
    onSuccess: () => {
      refresh();
      toast.success("Registered");
    },
    onError: (error) =>
      toast.error(describeMutationError(error, "register you for the event")),
  });
  const router = useRouter();
  const deleteEvent = api.event.delete.useMutation({
    onSuccess: () => void utils.event.getAll.invalidate(),
  });
  const unregister = api.event.unregister.useMutation({
    onSuccess: () => {
      refresh();
      toast.success("Unregistered");
    },
    onError: (error) =>
      toast.error(describeMutationError(error, "cancel your registration")),
  });

  const attending = useMemo(
    () =>
      (attendeesQuery.data ?? []).filter(
        (attendee) => attendee.status?.toUpperCase() !== "CANCELLED",
      ).length,
    [attendeesQuery.data],
  );
  const isRegistered = Boolean(
    event && registeredQuery.data?.some((entry) => entry.id === event.id),
  );
  const isOrganizer = Boolean(event && userId && event.organizerId === userId);

  return (
    <PageFrame variant="reading">
      <QueryRegion
        query={eventQuery}
        label="event"
        empty={{
          title: "This event isn't available",
          description: "It may have been removed, or it is not open to you.",
          action: (
            <Button asChild variant="outline">
              <Link href={feedRoutes.events}>Back to events</Link>
            </Button>
          ),
        }}
        isEmpty={(data) => !data.id}
      >
        {(loaded) => {
          const hosted = loaded as HostedEvent;
          const state = eventStateAt(
            new Date(loaded.startDate),
            new Date(loaded.endDate),
            Date.now(),
          );
          const full =
            typeof loaded.maxAttendees === "number" &&
            attending >= loaded.maxAttendees;
          const hostName = hosted.organizer?.name?.trim() || "the organizer";
          const place = loaded.location?.trim();

          let rsvp: ReactNode = null;
          if (state !== "ended" && !isOrganizer) {
            if (!userId) {
              rsvp = (
                <Button asChild>
                  <Link
                    href={`/auth/signin?callbackUrl=${encodeURIComponent(feedRoutes.event(loaded.id))}`}
                  >
                    Sign in to register
                  </Link>
                </Button>
              );
            } else if (registeredQuery.isError) {
              rsvp = (
                <span role="status" className="text-muted-foreground text-sm">
                  Registration status unavailable
                </span>
              );
            } else if (isRegistered) {
              rsvp = (
                <Button
                  variant="outline"
                  disabled={unregister.isPending}
                  onClick={() => unregister.mutate({ eventId: loaded.id })}
                >
                  Unregister
                </Button>
              );
            } else {
              rsvp = (
                <Button
                  disabled={register.isPending || full}
                  onClick={() => register.mutate({ eventId: loaded.id })}
                >
                  {full ? "Event is full" : "Register"}
                </Button>
              );
            }
          }

          return (
            <>
              <PageHeader
                title={loaded.title}
                kicker={loaded.type ? humanizeCode(loaded.type) : "Event"}
                crumbs={
                  <Link
                    href={feedRoutes.events}
                    className="focus-visible:outline-ring inline-flex items-center gap-1 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2"
                  >
                    <ArrowLeft aria-hidden className="size-4" />
                    Events
                  </Link>
                }
                actions={rsvp}
              />

              <div className="flex flex-wrap items-center gap-2">
                <StateBadge tone={EVENT_STATE_TONE[state]}>
                  {EVENT_STATE_LABEL[state]}
                </StateBadge>
                {isRegistered ? (
                  <StateBadge tone="success">Registered</StateBadge>
                ) : null}
              </div>

              <dl className="grid gap-4 text-sm sm:grid-cols-2">
                <div className="flex gap-3">
                  <CalendarDays
                    aria-hidden
                    className="mt-0.5 size-4 shrink-0"
                  />
                  <div>
                    <dt className="text-muted-foreground font-mono text-xs uppercase">
                      When
                    </dt>
                    <dd>
                      {formatEventRange(loaded.startDate, loaded.endDate)}
                    </dd>
                  </div>
                </div>
                <div className="flex gap-3">
                  <MapPin aria-hidden className="mt-0.5 size-4 shrink-0" />
                  <div>
                    <dt className="text-muted-foreground font-mono text-xs uppercase">
                      Where
                    </dt>
                    <dd>
                      {place ??
                        (loaded.isOnline ? "Online" : "To be announced")}
                    </dd>
                  </div>
                </div>
                <div className="flex gap-3">
                  <Users aria-hidden className="mt-0.5 size-4 shrink-0" />
                  <div>
                    <dt className="text-muted-foreground font-mono text-xs uppercase">
                      Attending
                    </dt>
                    <dd>
                      {attendeesQuery.isError
                        ? "Attendance unavailable"
                        : attendeesQuery.data
                          ? `${attending}${loaded.maxAttendees ? ` of ${loaded.maxAttendees}` : ""}`
                          : "Counting"}
                    </dd>
                  </div>
                </div>
                <div className="flex gap-3">
                  <Users aria-hidden className="mt-0.5 size-4 shrink-0" />
                  <div>
                    <dt className="text-muted-foreground font-mono text-xs uppercase">
                      Host
                    </dt>
                    <dd>
                      <Link
                        href={feedRoutes.person(loaded.organizerId)}
                        className="hover:underline"
                      >
                        {hostName}
                      </Link>
                    </dd>
                  </div>
                </div>
                {loaded.meetingUrl && (isRegistered || isOrganizer) ? (
                  <div className="flex gap-3 sm:col-span-2">
                    <Link2 aria-hidden className="mt-0.5 size-4 shrink-0" />
                    <div className="min-w-0">
                      <dt className="text-muted-foreground font-mono text-xs uppercase">
                        Join link
                      </dt>
                      <dd className="break-all">
                        {safeExternalUrl(loaded.meetingUrl) ? (
                          <a
                            href={
                              safeExternalUrl(loaded.meetingUrl) ?? undefined
                            }
                            rel="noopener noreferrer"
                            target="_blank"
                            className="hover:underline"
                          >
                            {loaded.meetingUrl}
                          </a>
                        ) : (
                          loaded.meetingUrl
                        )}
                      </dd>
                    </div>
                  </div>
                ) : null}
              </dl>

              {loaded.description ? (
                <p className="max-w-prose text-[15px] leading-relaxed whitespace-pre-wrap">
                  {loaded.description}
                </p>
              ) : null}

              <ShareToFeedButton
                subjectKind="EVENT"
                subjectId={loaded.id}
                canShare={isOrganizer}
              />

              {isOrganizer ? (
                <div>
                  <DeleteObjectControl
                    noun="event"
                    name={loaded.title}
                    consequence="Its registrations go with it and it leaves the feed. This cannot be undone."
                    onDelete={() => deleteEvent.mutateAsync({ id: loaded.id })}
                    onDeleted={() => router.push(feedRoutes.events)}
                  />
                </div>
              ) : null}
            </>
          );
        }}
      </QueryRegion>
    </PageFrame>
  );
}
