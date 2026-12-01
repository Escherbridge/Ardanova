"use client";

import { useState } from "react";
import Link from "next/link";
import { Search, Shield, UserCheck, UserPlus } from "lucide-react";

import { Button } from "~/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "~/components/ui/card";
import { Avatar, AvatarFallback, AvatarImage } from "~/components/ui/avatar";
import { FilterBar, FilterChip } from "~/components/ui/filter-bar";
import { PageFrame } from "~/components/ui/page-frame";
import { PageHeader } from "~/components/ui/page-header";
import { QueryRegion } from "~/components/ui/query-region";
import { cn } from "~/lib/utils";
import { handleTabListKeyDown } from "~/lib/accessibility";
import { api } from "~/trpc/react";
import { FeedLayout } from "~/components/layouts/feed-layout";

// Guilds have their own directory at /guilds; this page lists members only.
const peopleSubTabs: { id: string; label: string }[] = [
  { id: "all", label: "All people" },
  { id: "verified", label: "Verified" },
  { id: "newest", label: "Newest" },
];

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
  const [peopleTab, setPeopleTab] = useState("all");
  const [searchQuery, setSearchQuery] = useState("");

  // The public member list: `user.getAll` strips email, phone, role and trust score server-side.
  const usersQuery = api.user.getAll.useQuery({ limit: 100, page: 1 });
  const usersError = usersQuery.error;
  const users = usersQuery.data?.items ?? [];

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

  const totalCount = usersQuery.data?.totalCount ?? users.length;
  const hasActiveFilters = Boolean(query) || peopleTab !== "all";
  const clearFilters = () => {
    setPeopleTab("all");
    setSearchQuery("");
  };

  const peopleEmpty =
    users.length > 0
      ? {
          title: "No matches",
          action: (
            <Button variant="outline" onClick={clearFilters}>
              Clear filters
            </Button>
          ),
        }
      : { title: "No people yet" };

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
          <FilterBar
            trailing={
              hasActiveFilters ? (
                <Button
                  variant="ghost"
                  size="sm"
                  onClick={clearFilters}
                  className="text-muted-foreground"
                >
                  Clear all
                </Button>
              ) : undefined
            }
          >
            <div className="relative min-w-0 flex-1 basis-64">
              <label htmlFor="people-search" className="sr-only">
                Search people
              </label>
              <Search
                aria-hidden="true"
                className="text-muted-foreground absolute top-1/2 left-3 size-4 -translate-y-1/2"
              />
              <input
                type="text"
                id="people-search"
                value={searchQuery}
                onChange={(e) => setSearchQuery(e.target.value)}
                placeholder="Search people..."
                className="bg-card border-border text-foreground placeholder:text-muted-foreground focus:border-primary focus-visible:ring-ring w-full border-2 py-2 pr-4 pl-10 text-sm focus-visible:ring-2 focus-visible:outline-none"
              />
            </div>
            {searchQuery ? (
              <FilterChip
                label={`Search: ${searchQuery}`}
                onClear={() => setSearchQuery("")}
              />
            ) : null}
          </FilterBar>

          <div
            className="border-border -mx-4 flex overflow-x-auto border-b-2"
            role="tablist"
            aria-label="People filters"
            onKeyDown={handleTabListKeyDown}
          >
            {peopleSubTabs.map((tab) => (
              <button
                key={tab.id}
                type="button"
                onClick={() => setPeopleTab(tab.id)}
                role="tab"
                id={`people-filter-tab-${tab.id}`}
                aria-selected={peopleTab === tab.id}
                aria-controls="people-list-panel"
                tabIndex={peopleTab === tab.id ? 0 : -1}
                className={cn(
                  "relative flex min-h-11 min-w-24 flex-1 items-center justify-center px-3 py-2.5 text-sm font-medium whitespace-nowrap transition-colors",
                  peopleTab === tab.id
                    ? "text-foreground"
                    : "text-muted-foreground hover:text-foreground hover:bg-card",
                )}
              >
                {tab.label}
                {peopleTab === tab.id && (
                  <span className="bg-foreground absolute right-0 bottom-0 left-0 h-0.5" />
                )}
              </button>
            ))}
          </div>
        </div>
      </PageFrame>

      <div
        role="tabpanel"
        className="px-4"
        id="people-list-panel"
        aria-labelledby={`people-filter-tab-${peopleTab}`}
      >
        <QueryRegion
          query={usersQuery}
          label="people"
          isEmpty={() => sortedUsers.length === 0}
          empty={peopleEmpty}
        >
          {() => (
            <>
              <ul className="-mx-4">
                {sortedUsers.map((user) => (
                  <li
                    key={user.id}
                    className="border-border bg-card hover:bg-card/80 flex items-start gap-3 border-b-2 p-4 transition-colors"
                  >
                    <Link
                      href={`/dashboard/profile/${user.id}`}
                      aria-label={`Open ${user.name ?? "Anonymous member"} profile`}
                      className="focus-visible:ring-ring shrink-0 focus-visible:ring-2 focus-visible:outline-none"
                    >
                      <Avatar className="border-border hover:border-primary size-12 border-2 transition-colors">
                        {user.image ? (
                          <AvatarImage
                            src={user.image}
                            alt={user.name ?? "Member"}
                          />
                        ) : null}
                        <AvatarFallback className="bg-secondary text-foreground">
                          {user.name?.charAt(0) ?? "M"}
                        </AvatarFallback>
                      </Avatar>
                    </Link>
                    <div className="min-w-0 flex-1">
                      <div className="flex flex-wrap items-center gap-x-2">
                        <Link
                          href={`/dashboard/profile/${user.id}`}
                          className="text-foreground hover:text-primary font-medium break-words transition-colors"
                        >
                          {user.name ?? "Anonymous"}
                        </Link>
                        {user.verificationLevel !== "ANONYMOUS" && (
                          <Shield
                            className="text-success size-4"
                            role="img"
                            aria-label="Verified"
                          />
                        )}
                      </div>
                      {user.location ? (
                        <p className="text-muted-foreground text-sm">
                          {user.location}
                        </p>
                      ) : null}
                      {user.bio ? (
                        <p className="text-foreground mt-1 line-clamp-2 break-words">
                          {user.bio}
                        </p>
                      ) : null}
                    </div>
                    <FollowButton userId={user.id} />
                  </li>
                ))}
              </ul>
              {totalCount > users.length ? (
                <p className="text-muted-foreground py-4 text-sm">
                  Showing the first {users.length} of {totalCount} people.
                </p>
              ) : null}
            </>
          )}
        </QueryRegion>
      </div>
    </FeedLayout>
  );
}
