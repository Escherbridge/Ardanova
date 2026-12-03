"use client";

import { useSession } from "next-auth/react";

import {
  defaultFeedEnd,
  FeedKindEmpty,
  FeedKindFilter,
  FeedStream,
  RecordNotes,
  useFeedFilters,
} from "~/components/feed";
import { PageFrame } from "~/components/ui/page-frame";
import { useSubjectFollow } from "~/lib/feed/use-subject-follow";

/** One tag's stream under its `#tag` heading. */
export function TagFeed({ tag }: { tag: string }) {
  const { data: session } = useSession();
  const onToggleFollow = useSubjectFollow();
  const filters = useFeedFilters();

  return (
    <PageFrame variant="canvas" className="space-y-0 py-6 sm:py-10">
      <h1 className="border-foreground mb-6 border-b-2 pb-4 text-4xl leading-none break-words sm:text-5xl">
        <span className="text-primary">#</span>
        {tag}
      </h1>
      {/* A tag stream carries PROPOSAL and FUNDING cards too; the notes go above it, as on Home below lg. */}
      <RecordNotes className="mb-6" />
      <div className="mb-4">
        <FeedKindFilter
          kinds={filters.kinds}
          onToggleKind={filters.toggleKind}
          onClearKinds={filters.clearKinds}
        />
      </div>
      <FeedStream
        key={tag}
        kinds={filters.kinds}
        scope={`tag:${tag}`}
        renderEnd={(state) =>
          state.isEmpty && filters.kinds.length > 0 ? (
            <FeedKindEmpty
              kinds={filters.kinds}
              onClearKinds={filters.clearKinds}
            />
          ) : (
            defaultFeedEnd(state)
          )
        }
        label={`#${tag}`}
        viewerId={session?.user?.id ?? null}
        viewerName={session?.user?.name ?? null}
        onToggleFollow={onToggleFollow}
      />
    </PageFrame>
  );
}
