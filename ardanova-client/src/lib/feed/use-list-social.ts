"use client";

import { useCallback, useMemo } from "react";
import { useSession } from "next-auth/react";

import type { FeedCardProps } from "~/components/feed/feed-card";
import {
  FEED_SOCIAL_MAX_IDS,
  type FeedSocial,
  type FeedSubjectKind,
} from "~/lib/contracts/feed-contract";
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
  // The API takes one page of ids at a time (opportunities list up to 100 rows): one call per chunk.
  const idKey = [...new Set(ids)]
    .filter((id) => /^[A-Za-z0-9_-]{1,100}$/.test(id))
    .sort()
    .join(",");
  const chunks = useMemo(() => {
    const sorted = idKey ? idKey.split(",") : [];
    return Array.from(
      { length: Math.ceil(sorted.length / FEED_SOCIAL_MAX_IDS) },
      (_, index) =>
        sorted.slice(
          index * FEED_SOCIAL_MAX_IDS,
          (index + 1) * FEED_SOCIAL_MAX_IDS,
        ),
    );
  }, [idKey]);
  const results = api.useQueries((t) =>
    chunks.map((chunk) =>
      t.feed.social({ kind, ids: chunk }, { staleTime: 30_000 }),
    ),
  );
  const bySubject = useMemo(() => {
    const items = new Map<string, FeedSocial>();
    for (const result of results)
      for (const item of result.data?.items ?? [])
        items.set(item.subjectId, item);
    return items;
    // eslint-disable-next-line react-hooks/exhaustive-deps -- `results` is a new array each render; its data identities are what matter.
  }, [results.map((result) => result.dataUpdatedAt).join(",")]);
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
