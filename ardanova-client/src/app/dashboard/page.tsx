"use client";

import { useMemo, useRef, useState } from "react";
import Link from "next/link";
import { useSession } from "next-auth/react";
import { ArrowUpRight } from "lucide-react";

import {
  FeedStream,
  FeedViews,
  FieldNoteComposer,
  IntroduceYourself,
  RecordNotes,
  defaultFeedEnd,
  requestCompose,
  useFeedFilters,
  type ComposerAuthor,
  type FeedEndState,
  type FeedStreamHandle,
} from "~/components/feed";
import { FEED_KIND_LABELS } from "~/components/feed/composer/composer-kinds";
import {
  HomeModeSwitch,
  MarketMovers,
  MarketView,
  useHomeMode,
} from "~/components/market";
import { SetupPrompt } from "~/components/onboarding/setup-prompt";
import { Button } from "~/components/ui/button";
import { EmptyState } from "~/components/ui/empty-state";
import type { FeedSubjectKind, FeedView } from "~/lib/contracts/feed-contract";
import { feedRoutes } from "~/lib/feed/routes";
import type { FeedKitCard } from "~/lib/feed/types";
import { useSubjectFollow } from "~/lib/feed/use-subject-follow";
import { api } from "~/trpc/react";

const RAIL_ITEM_LIMIT = 3;

/** Home is the feed: composer, views, ranked stream, cold-start row; "Your work" and the record notes in the rail. See ./AGENTS.md. */
export default function HomePage() {
  const { data: session } = useSession();
  const viewerId = session?.user?.id;
  const viewerName = session?.user?.name;
  const viewerImage = session?.user?.image;
  const viewer = useMemo<ComposerAuthor | null>(
    () =>
      viewerId ? { id: viewerId, name: viewerName, image: viewerImage } : null,
    [viewerId, viewerName, viewerImage],
  );

  const streamRef = useRef<FeedStreamHandle>(null);
  const filters = useFeedFilters();
  const onToggleFollow = useSubjectFollow();
  const { mode, selectMode, prefetchMarket } = useHomeMode();
  // The market mounts on first visit and stays, so switching back keeps its filters and loaded pages.
  const [marketMounted, setMarketMounted] = useState(false);
  if (mode === "market" && !marketMounted) setMarketMounted(true);

  const renderEnd = (state: FeedEndState) => (
    <>
      {state.isEmpty ? (
        <FeedEmpty
          view={filters.view}
          kinds={filters.kinds}
          signedIn={viewer !== null}
          onClearKinds={filters.clearKinds}
        />
      ) : (
        defaultFeedEnd(state)
      )}
      {/* Below lg the rail is hidden, so the notes close the stream instead of preceding its first card. */}
      <RecordNotes className="mt-6 lg:hidden" />
    </>
  );

  return (
    <div className="grid gap-x-12 gap-y-10 py-6 sm:py-10 lg:grid-cols-[minmax(0,1fr)_16rem]">
      <h1 className="sr-only">Home</h1>

      <div className="min-w-0 space-y-6">
        <HomeModeSwitch
          mode={mode}
          onSelect={selectMode}
          onIntent={prefetchMarket}
        />
        <div
          id="home-mode-panel-feed"
          role="tabpanel"
          aria-labelledby="home-mode-tab-feed"
          hidden={mode !== "feed"}
          className="space-y-6"
        >
          <SetupPrompt />
          {viewer ? (
            <>
              <IntroduceYourself enabled />
              <section id="compose" aria-label="Post an update">
                <FieldNoteComposer
                  author={viewer}
                  onPublishResult={(result) =>
                    void streamRef.current?.restartAndReveal(result.cardId)
                  }
                />
              </section>
            </>
          ) : null}
          <FeedViews
            view={filters.view}
            kinds={filters.kinds}
            onSelectView={filters.selectView}
            onToggleKind={filters.toggleKind}
            onClearKinds={filters.clearKinds}
          />
          <FeedStream
            ref={streamRef}
            scope="home"
            view={filters.view}
            kinds={filters.kinds}
            showUpdates
            viewerId={viewer?.id ?? null}
            viewerName={viewer?.name ?? null}
            onToggleFollow={onToggleFollow}
            renderEnd={renderEnd}
          />
        </div>
        <div
          id="home-mode-panel-market"
          role="tabpanel"
          aria-labelledby="home-mode-tab-market"
          hidden={mode !== "market"}
        >
          {marketMounted ? <MarketView /> : null}
        </div>
      </div>

      <aside
        aria-label={
          mode === "market" ? "Market movers" : "Your work and records"
        }
        className="hidden space-y-8 lg:sticky lg:top-24 lg:block lg:self-start"
      >
        {mode === "market" ? (
          <MarketMovers />
        ) : (
          <>
            <YourWork enabled={viewer !== null} />
            <RecordNotes />
          </>
        )}
      </aside>
    </div>
  );
}

/** What an empty stream says: it depends on the view and on any kind filter that emptied it. */
function FeedEmpty({
  view,
  kinds,
  signedIn,
  onClearKinds,
}: {
  view: FeedView;
  kinds: readonly FeedSubjectKind[];
  signedIn: boolean;
  onClearKinds: () => void;
}) {
  if (kinds.length > 0) {
    const [only] = kinds;
    return (
      <EmptyState
        variant="compact"
        title={
          kinds.length === 1 && only
            ? `No ${FEED_KIND_LABELS[only].plural.toLowerCase()} here`
            : "Nothing matches these filters"
        }
        action={
          <Button type="button" variant="outline" onClick={onClearKinds}>
            Clear filter
          </Button>
        }
      />
    );
  }
  const postAnUpdate = signedIn ? (
    <Button type="button" onClick={() => requestCompose()}>
      Post an update
    </Button>
  ) : undefined;
  switch (view) {
    case "needs-you":
      return <EmptyState variant="compact" title="Nothing needs you" />;
    case "following":
      return (
        <EmptyState variant="compact" title="Nothing from your follows yet" />
      );
    case "mine":
      return (
        <EmptyState
          variant="compact"
          title="You haven't posted yet"
          action={postAnUpdate}
        />
      );
    default:
      return (
        <EmptyState
          variant="compact"
          title="No posts yet"
          action={postAnUpdate}
        />
      );
  }
}

/** Where a Needs-you card leads: its task, project, job post, guild or events page; null where it has no page. */
function railHrefFor(card: FeedKitCard): string | null {
  const subject = card.subject;
  if (subject?.kind === "TASK") return feedRoutes.task(subject.id);
  if (card.task) return feedRoutes.task(card.task.id);
  if (subject?.kind === "OPPORTUNITY" && card.opportunity) {
    return feedRoutes.opportunity(card.opportunity);
  }
  if (subject?.kind === "EVENT") return feedRoutes.events;
  if (subject?.kind === "GUILD" && card.guild) {
    return feedRoutes.guild(card.guild.slug);
  }
  if (card.project) return feedRoutes.project(card.project.slug);
  return null;
}

/** Rail (lg+): the top three of the Needs-you view, so the rail and the view cannot disagree. */
function YourWork({ enabled }: { enabled: boolean }) {
  const needsYou = api.feed.getPage.useQuery(
    { limit: RAIL_ITEM_LIMIT, scope: "home", view: "needs-you" },
    { enabled, refetchOnWindowFocus: false },
  );
  const items = needsYou.data?.items.slice(0, RAIL_ITEM_LIMIT) ?? [];

  return (
    <section aria-labelledby="your-work-heading" className="hidden lg:block">
      <h2
        id="your-work-heading"
        className="border-foreground text-muted-foreground border-b-2 pb-2 font-mono text-xs font-semibold tracking-[0.08em] uppercase"
      >
        Your work
      </h2>
      {needsYou.isPending && enabled ? (
        <p role="status" className="text-muted-foreground py-3 text-sm">
          Loading
        </p>
      ) : needsYou.isError ? (
        <p role="alert" className="py-3 text-sm">
          Your work didn&apos;t load.
        </p>
      ) : items.length === 0 ? (
        <div className="space-y-2 py-3">
          <p className="text-muted-foreground text-sm">Nothing needs you.</p>
          <Link
            href="/opportunities"
            className="inline-flex min-h-8 items-center gap-1 text-sm font-semibold underline-offset-4 hover:underline"
          >
            Find open work
            <ArrowUpRight aria-hidden className="size-3.5" />
          </Link>
        </div>
      ) : (
        <ol>
          {items.map((card) => {
            const href = railHrefFor(card);
            const content = (
              <>
                <span className="text-muted-foreground block font-mono text-xs tracking-[0.06em] uppercase">
                  {card.state?.label ?? "Needs you"}
                </span>
                <span className="mt-0.5 line-clamp-2 block text-sm leading-snug font-semibold">
                  {card.title ?? card.body}
                </span>
              </>
            );
            return (
              <li key={card.id} className="border-border border-b">
                {href ? (
                  <Link
                    href={href}
                    className="hover:bg-secondary focus-visible:bg-secondary block py-3 transition-colors"
                  >
                    {content}
                  </Link>
                ) : (
                  <div className="py-3">{content}</div>
                )}
              </li>
            );
          })}
        </ol>
      )}
    </section>
  );
}
