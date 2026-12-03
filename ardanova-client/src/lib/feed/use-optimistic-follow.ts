"use client";

import { useCallback, useState } from "react";
import { toast } from "sonner";

import { describeMutationError } from "~/components/ui/query-error-copy";
import type { FeedSubject } from "~/lib/feed/types";

/** Handler a card's Follow toggle calls; a rejected promise reverts the optimistic state. */
export type OnToggleFollow = (
  subject: FeedSubject,
  follow: boolean,
) => void | Promise<unknown>;

/** Per-subject optimistic Follow state, so every card of one project flips together and a failure reverts. */
export function useOptimisticFollow(
  onToggleFollow: OnToggleFollow | undefined,
) {
  const [followOverrides, setFollowOverrides] = useState<
    Record<string, boolean>
  >({});
  const [followPending, setFollowPending] = useState<ReadonlySet<string>>(
    () => new Set(),
  );

  const toggleFollow = useCallback(
    (subject: FeedSubject, follow: boolean) => {
      if (!onToggleFollow) return;
      const settle = (pending: boolean) =>
        setFollowPending((current) => {
          const next = new Set(current);
          if (pending) next.add(subject.key);
          else next.delete(subject.key);
          return next;
        });

      setFollowOverrides((current) => ({ ...current, [subject.key]: follow }));
      settle(true);
      void Promise.resolve()
        .then(() => onToggleFollow(subject, follow))
        .catch((error: unknown) => {
          setFollowOverrides((current) => ({
            ...current,
            [subject.key]: !follow,
          }));
          toast.error(
            describeMutationError(
              error,
              `${follow ? "follow" : "unfollow"} ${subject.name}`,
            ),
          );
        })
        .finally(() => settle(false));
    },
    [onToggleFollow],
  );

  return { followOverrides, followPending, toggleFollow };
}
