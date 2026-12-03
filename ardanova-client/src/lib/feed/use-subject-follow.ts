"use client";

import { useCallback } from "react";

import type { FeedSubject } from "~/lib/feed/types";
import { useInvalidateFeedSurfaces } from "~/lib/feed/use-invalidate-feed-surfaces";
import { api } from "~/trpc/react";

/**
 * FeedStream's `onToggleFollow`: a project subject goes through the project follow procedures, a guild subject
 * through guild follow. The promise rejects on failure so FeedStream reverts. Home, tag pages and the project page
 * share it; see components/feed/AGENTS.md §FeedStream.
 */
export function useSubjectFollow() {
  const { mutateAsync: followProject } =
    api.project.followProject.useMutation();
  const { mutateAsync: unfollowProject } =
    api.project.unfollowProject.useMutation();
  const { mutateAsync: followGuild } = api.guild.followGuild.useMutation();
  const { mutateAsync: unfollowGuild } = api.guild.unfollowGuild.useMutation();
  const invalidateSurfaces = useInvalidateFeedSurfaces();

  return useCallback(
    async (subject: FeedSubject, follow: boolean): Promise<unknown> => {
      const done =
        subject.type === "project"
          ? await (follow
              ? followProject({ projectId: subject.id })
              : unfollowProject({ projectId: subject.id }))
          : await (follow
              ? followGuild({ guildId: subject.id })
              : unfollowGuild({ guildId: subject.id }));
      void invalidateSurfaces();
      return done;
    },
    [
      followProject,
      unfollowProject,
      followGuild,
      unfollowGuild,
      invalidateSurfaces,
    ],
  );
}
