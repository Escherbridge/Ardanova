"use client";

import { useCallback, useMemo } from "react";
import { useSession } from "next-auth/react";

import type { FeedCardProps } from "~/components/feed/feed-card";
import type { FeedSubjectKind } from "~/lib/contracts/feed-contract";
import { feedSubjectOf } from "~/lib/feed/stream";
import type { FeedKitCard } from "~/lib/feed/types";
import { withSocial } from "~/lib/feed/list-cards";
import { useOptimisticFollow } from "~/lib/feed/use-optimistic-follow";
import { useSubjectFollow } from "~/lib/feed/use-subject-follow";
import { api } from "~/trpc/react";

type ListCardProps = Pick<
  FeedCardProps,
  | "card"
  | "postBacked"
  | "viewerId"
  | "viewerName"
  | "following"
  | "followPending"
  | "onToggleFollow"
>;

/**
 * A list page's social layer: one batched `feed.social` read for the page's object ids, and `cardProps` turning a mapped
 * row into the card props the stream's card gets (post id, counters, Follow). See components/feed/AGENTS.md list rows.
 */
export function useListSocial(kind: FeedSubjectKind, ids: readonly string[]) {
  const { data: session } = useSession();
  const sortedIds = useMemo(() => [...new Set(ids)].sort(), [ids]);
  const { data } = api.feed.social.useQuery(
    { kind, ids: sortedIds },
    { enabled: sortedIds.length > 0, staleTime: 30_000 },
  );
  const bySubject = useMemo(
    () => new Map((data?.items ?? []).map((item) => [item.subjectId, item])),
    [data],
  );
  const { followOverrides, followPending, toggleFollow } =
    useOptimisticFollow(useSubjectFollow());

  const cardProps = useCallback(
    (row: FeedKitCard): ListCardProps => {
      const objectId = row.subject?.id ?? row.id;
      const social = bySubject.get(objectId);
      const card = withSocial(row, social);
      const subjectKey = feedSubjectOf(card)?.key;
      return {
        card,
        postBacked: social !== undefined,
        viewerId: social ? session?.user?.id : undefined,
        viewerName: social ? session?.user?.name : undefined,
        following: subjectKey ? followOverrides[subjectKey] : undefined,
        followPending: subjectKey ? followPending.has(subjectKey) : false,
        // A row with no post shows no social controls, Follow included.
        onToggleFollow: social ? toggleFollow : undefined,
      };
    },
    [bySubject, session, followOverrides, followPending, toggleFollow],
  );

  return { cardProps };
}
