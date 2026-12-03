"use client";

import { useCallback } from "react";

import { api } from "~/trpc/react";

/**
 * After a like, reply or Follow: mark the stream and every list row's social read stale so the other surface refetches on its
 * next view. `refetchType: "none"` keeps the surface on screen from reshuffling under the reader.
 */
export function useInvalidateFeedSurfaces() {
  const utils = api.useUtils();
  return useCallback(async () => {
    await Promise.all([
      utils.feed.social.invalidate(undefined, { refetchType: "none" }),
      utils.feed.getPage.invalidate(undefined, { refetchType: "none" }),
    ]);
  }, [utils]);
}
