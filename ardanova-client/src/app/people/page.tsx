"use client";

import { useMemo } from "react";
import { UserCheck, UserPlus } from "lucide-react";

import { Button } from "~/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "~/components/ui/card";
import { PageFrame } from "~/components/ui/page-frame";
import { PageHeader } from "~/components/ui/page-header";
import { FeedCard } from "~/components/feed/feed-card";
import { FeedListToolbar } from "~/components/feed/feed-list-toolbar";
import {
  FeedListFooter,
  FeedListRegion,
  useRevealMore,
} from "~/components/feed/feed-list-parts";
import { useUrlFilters } from "~/components/feed/use-url-filters";
import { personCard } from "~/lib/feed/list-cards";
import { cn } from "~/lib/utils";
import { api } from "~/trpc/react";
import { FeedLayout } from "~/components/layouts/feed-layout";

// Guilds have their own directory at /guilds; this page lists members only.
const SHOW_OPTIONS = [
  { id: "all", label: "All people" },
  { id: "verified", label: "Verified" },
  { id: "newest", label: "Newest" },
] as const;

const PEOPLE_FILTER_DEFAULTS = { q: "", show: "all" } as const;

function FollowButton({
  userId,
  className,
}: {
  userId: string;
  className?: string;
}) {
  const utils = api.useUtils();
  const {
    data: isFollowing,
    isLoading,
    error: followStateError,
  } = api.user.isFollowing.useQuery({ userId }, { retry: false });

  const followMutation = api.user.follow.useMutation({
    onSuccess: () => {
      void utils.user.isFollowing.invalidate({ userId });
      void utils.user.getFollowCounts.invalidate({ userId });
    },
  });

  const unfollowMutation = api.user.unfollow.useMutation({
    onSuccess: () => {
      void utils.user.isFollowing.invalidate({ userId });
      void utils.user.getFollowCounts.invalidate({ userId });
    },
  });

  const isPending = followMutation.isPending || unfollowMutation.isPending;

  if (isLoading || followStateError) return null;

  if (isFollowing) {
    return (
      <Button
        variant="outline"
        size="sm"
        className={cn("gap-1.5", className)}
        onClick={(e) => {
          e.preventDefault();
          e.stopPropagation();
          unfollowMutation.mutate({ userId });
        }}
        disabled={isPending}
      >
        <UserCheck className="size-4" />
        <span className="text-xs">Following</span>
      </Button>
    );
  }

  return (
    <Button
      variant="neon"
      size="sm"
      className={cn("gap-1.5", className)}
      onClick={(e) => {
        e.preventDefault();
        e.stopPropagation();
        followMutation.mutate({ userId });
      }}
      disabled={isPending}
    >
      <UserPlus className="size-4" />
      <span className="text-xs">Follow</span>
    </Button>
  );
}

export default function PeoplePage() {
  const { values, set, reset } = useUrlFilters(PEOPLE_FILTER_DEFAULTS);
  const peopleTab = values.show;
  const searchQuery = values.q;

  // The public member list: `user.getAll` strips email, phone, role and trust score server-side.
  // It pages by number and has no search, so the first 100 are fetched once and filtered and revealed here.
  const usersQuery = api.user.getAll.useQuery({ limit: 100, page: 1 });
  const usersError = usersQuery.error;
  const users = useMemo(
    () => usersQuery.data?.items ?? [],
    [usersQuery.data?.items],
  );

  const query = searchQuery.trim().toLowerCase();
  const filteredUsers = users.filter((user) => {
    if (peopleTab === "verified" && user.verificationLevel === "ANONYMOUS")
      return false;
    if (!query) return true;
    return (
      Boolean(user.name?.toLowerCase().includes(query)) ||
      Boolean(user.bio?.toLowerCase().includes(query)) ||
      Boolean(user.location?.toLowerCase().includes(query))
    );
  });
  const sortedUsers =
    peopleTab === "newest"
      ? [...filteredUsers].sort(
          (a, b) =>
            new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime(),
        )
      : filteredUsers;
  const reveal = useRevealMore(sortedUsers, `${query}|${peopleTab}`);

  const totalCount = usersQuery.data?.totalCount ?? users.length;
  const hasActiveFilters = Boolean(query) || peopleTab !== "all";

  return (
    <FeedLayout
      sidebar={
        <>
          <Card>
            <CardHeader className="pb-3">
              <CardTitle className="text-base">This view</CardTitle>
            </CardHeader>
            <CardContent className="space-y-3">
              <div className="flex justify-between">
                <span className="text-muted-foreground text-sm">People</span>
                <span className="text-foreground font-medium">
                  {usersError ? "—" : filteredUsers.length}
                </span>
              </div>
              <div className="flex justify-between">
                <span className="text-muted-foreground text-sm">
                  Verified people
                </span>
                <span className="text-foreground font-medium">
                  {usersError
                    ? "—"
                    : filteredUsers.filter(
                        (user) => user.verificationLevel !== "ANONYMOUS",
                      ).length}
                </span>
              </div>
            </CardContent>
          </Card>
          <div className="text-muted-foreground px-2 text-xs">
            <p>&copy; 2026 ArdaNova</p>
          </div>
        </>
      }
    >
      <PageFrame variant="canvas" className="px-4 pt-4">
        <PageHeader title="People" />

        <div className="space-y-4 pt-4">
          <FeedListToolbar
            idPrefix="people"
            searchLabel="Search people"
            query={searchQuery}
            onQueryChange={(value) => set({ q: value }, { replace: true })}
            fields={[
              {
                id: "show",
                label: "Show",
                value: peopleTab,
                defaultValue: PEOPLE_FILTER_DEFAULTS.show,
                options: SHOW_OPTIONS,
              },
            ]}
            onFieldChange={(id, value) => set({ [id]: value })}
            onClearAll={() => reset()}
          />
        </div>
      </PageFrame>

      <div className="px-4 pt-4">
        <FeedListRegion
          isPending={usersQuery.isPending}
          error={usersError}
          onRetry={() => void usersQuery.refetch()}
          errorTitle="People didn't load."
          count={sortedUsers.length}
          filtered={hasActiveFilters}
          empty={{ title: "No people yet" }}
        >
          <div role="list" className="-mx-4 flex flex-col">
            {reveal.visible.map((user) => (
              <div role="listitem" key={user.id}>
                <FeedCard
                  card={personCard({
                    id: user.id,
                    name: user.name,
                    image: user.image,
                    bio: user.bio,
                    location: user.location,
                    verified: user.verificationLevel !== "ANONYMOUS",
                    createdAt: user.createdAt,
                  })}
                  listing={{
                    secondary: <FollowButton userId={user.id} />,
                  }}
                />
              </div>
            ))}
          </div>
          <FeedListFooter
            hasMore={reveal.hasMore}
            loadedCount={reveal.loadedCount}
            onLoadMore={reveal.loadMore}
          />
          {totalCount > users.length ? (
            <p className="text-muted-foreground py-4 text-sm">
              Showing the first {users.length} of {totalCount} people.
            </p>
          ) : null}
        </FeedListRegion>
      </div>
    </FeedLayout>
  );
}
