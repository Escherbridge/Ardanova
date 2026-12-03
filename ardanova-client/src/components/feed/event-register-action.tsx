"use client";

import { toast } from "sonner";

import { Button } from "~/components/ui/button";
import { describeMutationError } from "~/components/ui/query-error-copy";
import { api } from "~/trpc/react";

/** An event card's one primary action for a signed-in reader: Register or Unregister in place (one shared registrations read). */
export function EventRegisterAction({ eventId }: { eventId: string }) {
  const utils = api.useUtils();
  const registered = api.event.getRegisteredEvents.useQuery(undefined, {
    refetchOnWindowFocus: false,
  });
  const settle = (message: string) => {
    void utils.event.getAll.invalidate();
    void utils.event.getRegisteredEvents.invalidate();
    toast.success(message);
  };
  const register = api.event.register.useMutation({
    onSuccess: () => settle("Registered"),
    onError: (error) =>
      toast.error(describeMutationError(error, "register you for the event")),
  });
  const unregister = api.event.unregister.useMutation({
    onSuccess: () => settle("Unregistered"),
    onError: (error) =>
      toast.error(describeMutationError(error, "cancel your registration")),
  });

  if (registered.isError) {
    return (
      <span
        role="status"
        data-primary-action=""
        className="text-muted-foreground text-sm"
      >
        Registration status unavailable
      </span>
    );
  }
  const isRegistered = (registered.data ?? []).some(
    (event) => event.id === eventId,
  );
  return isRegistered ? (
    <Button
      type="button"
      size="sm"
      variant="outline"
      data-primary-action=""
      disabled={unregister.isPending}
      onClick={() => unregister.mutate({ eventId })}
    >
      Unregister
    </Button>
  ) : (
    <Button
      type="button"
      size="sm"
      data-primary-action=""
      disabled={register.isPending || registered.isPending}
      onClick={() => register.mutate({ eventId })}
    >
      Register
    </Button>
  );
}
