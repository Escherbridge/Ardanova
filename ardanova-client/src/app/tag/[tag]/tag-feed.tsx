"use client";

import { useSession } from "next-auth/react";

import { FeedStream, RecordNotes } from "~/components/feed";
import { PageFrame } from "~/components/ui/page-frame";
import { useSubjectFollow } from "~/lib/feed/use-subject-follow";

/** One tag's stream under its `#tag` heading. */
export function TagFeed({ tag }: { tag: string }) {
  const { data: session } = useSession();
  const onToggleFollow = useSubjectFollow();

  return (
    <PageFrame variant="canvas" className="space-y-0 py-6 sm:py-10">
      <h1 className="border-foreground mb-6 border-b-2 pb-4 text-4xl leading-none break-words sm:text-5xl">
        <span className="text-primary">#</span>
        {tag}
      </h1>
      {/* A tag stream carries PROPOSAL and FUNDING cards too; the notes go above it, as on Home below lg. */}
      <RecordNotes className="mb-6" />
      <FeedStream
        key={tag}
        scope={`tag:${tag}`}
        label={`#${tag}`}
        viewerId={session?.user?.id ?? null}
        viewerName={session?.user?.name ?? null}
        onToggleFollow={onToggleFollow}
      />
    </PageFrame>
  );
}
