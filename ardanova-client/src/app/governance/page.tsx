"use client";

import { useState, useEffect } from "react";
import Link from "next/link";
import {
  Search,
  Filter,
  ArrowUpRight,
  Sparkles,
  Timer,
  ThumbsUp,
  ThumbsDown,
  Users,
  Scale,
  SlidersHorizontal,
} from "lucide-react";

import { Button } from "~/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "~/components/ui/card";
import { Badge } from "~/components/ui/badge";
import { Avatar, AvatarFallback, AvatarImage } from "~/components/ui/avatar";
import { FilterBar, FilterChip } from "~/components/ui/filter-bar";
import { PageFrame } from "~/components/ui/page-frame";
import { PageHeader } from "~/components/ui/page-header";
import { Progress } from "~/components/ui/progress";
import { QueryRegion } from "~/components/ui/query-region";
import { StateBadge, type StateTone } from "~/components/ui/state-badge";
import { cn } from "~/lib/utils";
import { handleTabListKeyDown } from "~/lib/accessibility";
import { api } from "~/trpc/react";
import { FeedLayout } from "~/components/layouts/feed-layout";
import type { Proposal as ApiProposal } from "~/lib/api/ardanova/endpoints/governance";
import {
  quorumProgressPercent,
  readProposalOptions,
  type TallyOption,
} from "~/components/governance/proposal-tally";

// Types for display
interface DisplayProposal {
  id: string;
  title: string;
  type: string;
  status: string;
  project: { id: string; name: string; slug: string };
  creator: { id: string; name: string; avatar?: string };
  description: string;
  options: TallyOption[];
  /** Declared quorum, as a share of members. */
  quorum: number;
  /** Turnout toward quorum, 0-100, in members. */
  currentQuorum: number;
  quorumReached: boolean;
  votesNeededForQuorum: number;
  threshold: number;
  totalVotes: number;
  eligibleMembers: number;
  votingEnds: Date;
  createdAt: Date;
}

// Transform API proposal to display format
interface ProposalWithRelations extends ApiProposal {
  votesCount?: number;
  totalVotingPower?: number;
  project?: {
    id?: string | null;
    title?: string | null;
    slug?: string | null;
  };
  creator?: {
    id?: string | null;
    name?: string | null;
    image?: string | null;
  };
}

function transformProposal(
  apiProposal: ProposalWithRelations,
): DisplayProposal {
  // Labels come from the proposal's declared options; counts come from the API tally.
  const options = readProposalOptions(
    apiProposal.options,
    apiProposal.votesByChoice,
  );

  // Quorum is turnout in members against the API's own threshold, never ballots over ballots.
  const votesCount = apiProposal.votesCount ?? 0;
  const eligibleMembers = apiProposal.eligibleMembers ?? 0;
  const votesNeededForQuorum = apiProposal.votesNeededForQuorum ?? 0;
  const currentQuorum = quorumProgressPercent(votesCount, votesNeededForQuorum);

  return {
    id: apiProposal.id,
    title: apiProposal.title,
    type: apiProposal.type,
    status: apiProposal.status,
    project: {
      id: apiProposal.project?.id || apiProposal.projectId,
      name: apiProposal.project?.title || "Project",
      slug: apiProposal.project?.slug || "",
    },
    creator: {
      id: apiProposal.creator?.id || apiProposal.creatorId,
      name: apiProposal.creator?.name || "Unknown",
      avatar: apiProposal.creator?.image ?? undefined,
    },
    description: apiProposal.description,
    options,
    quorum: apiProposal.quorum,
    currentQuorum,
    quorumReached: apiProposal.quorumReached ?? false,
    votesNeededForQuorum,
    threshold: apiProposal.threshold,
    totalVotes: votesCount,
    eligibleMembers,
    votingEnds: apiProposal.votingEnd
      ? new Date(apiProposal.votingEnd)
      : new Date(),
    createdAt: new Date(apiProposal.createdAt),
  };
}

// Feed tabs for governance
const governanceTabs: { id: string; label: string }[] = [
  { id: "all", label: "All" },
  { id: "active", label: "Active" },
  { id: "passed", label: "Passed" },
  { id: "rejected", label: "Rejected" },
];

// Proposal type variants
const typeVariants: Record<
  string,
  | "neon"
  | "neon-pink"
  | "neon-green"
  | "neon-purple"
  | "warning"
  | "secondary"
  | "destructive"
> = {
  Treasury: "neon-green",
  Governance: "neon-purple",
  Strategic: "neon",
  Operational: "secondary",
  Emergency: "destructive",
  Constitutional: "warning",
  Token: "neon-pink",
};

const CLOSING_SOON_MS = 24 * 60 * 60 * 1000;

/** Tone for a proposal's state label: open reads system, closing soon warns, passed succeeds, rejected fails. */
function proposalStateTone(
  status: string,
  votingEnds: Date,
  now: number,
): StateTone {
  if (status === "Active")
    return votingEnds.getTime() - now <= CLOSING_SOON_MS ? "warning" : "system";
  if (status === "Passed" || status === "Executed") return "success";
  if (status === "Rejected") return "danger";
  return "neutral";
}

/**
 * What a sponsor reads for a proposal's actual type, keyed on the value the API serialises
 * (ArdaNova.Domain.Models.Enums.ProposalType, e.g. "SHARES") — never on the browse page's own
 * filter vocabulary below, which speaks its own separate ids. A sponsor funds project units,
 * and is never asked to know what a token is.
 */
const proposalTypeLabels: Record<string, string> = {
  SHARES: "Project units",
};

function proposalTypeLabel(type: string): string {
  return proposalTypeLabels[type] ?? type;
}

// Filter options. Ids are this page's own filter vocabulary, translated to the API enum
// server-side (see governance.ts's proposalTypeFilterToName) — independent of the label map
// above, which speaks the API enum directly.
const proposalTypeFilters = [
  { id: "all", label: "All Types" },
  { id: "Treasury", label: "Treasury" },
  { id: "Governance", label: "Governance" },
  { id: "Strategic", label: "Strategic" },
  { id: "Operational", label: "Operational" },
  { id: "Emergency", label: "Emergency" },
  { id: "Constitutional", label: "Constitutional" },
  { id: "Token", label: "Project units" },
];

function proposalTypeFilterLabel(filterId: string): string {
  return proposalTypeFilters.find((f) => f.id === filterId)?.label ?? filterId;
}

const proposalStatusFilters = [
  { id: "all", label: "All Statuses" },
  { id: "Active", label: "Active" },
  { id: "Passed", label: "Passed" },
  { id: "Rejected", label: "Rejected" },
  { id: "Executed", label: "Executed" },
  { id: "Expired", label: "Expired" },
  { id: "Cancelled", label: "Withdrawn" },
];

/** Proposals fetched per page; the API pages, so nothing past this many is ever silently dropped. */
const PROPOSALS_PER_PAGE = 50;

const quorumFilters = [
  { id: "all", label: "Any Quorum" },
  { id: "reached", label: "Quorum Reached" },
  { id: "not-reached", label: "Below Quorum" },
];

const timeFilters = [
  { id: "all", label: "All Time" },
  { id: "day", label: "Ending in 24h" },
  { id: "week", label: "Ending in 7 days" },
  { id: "month", label: "Created this month" },
];

function formatTimeRemaining(date: Date): string {
  const now = new Date();
  const diffMs = date.getTime() - now.getTime();

  if (diffMs < 0) return "Ended";

  const diffHours = Math.floor(diffMs / (1000 * 60 * 60));
  const diffDays = Math.floor(diffHours / 24);

  if (diffDays > 0) return `${diffDays}d ${diffHours % 24}h left`;
  if (diffHours > 0) return `${diffHours}h left`;
  return "< 1h left";
}

function formatRelativeTime(date: Date): string {
  const now = new Date();
  const diffMs = now.getTime() - date.getTime();
  const diffDay = Math.floor(diffMs / (1000 * 60 * 60 * 24));

  if (diffDay === 0) return "Today";
  if (diffDay === 1) return "Yesterday";
  if (diffDay < 7) return `${diffDay}d ago`;
  return date.toLocaleDateString();
}

function labelFor(filters: { id: string; label: string }[], id: string) {
  return filters.find((filter) => filter.id === id)?.label ?? id;
}

export default function GovernancePage() {
  const [activeTab, setActiveTab] = useState("all");
  const [searchQuery, setSearchQuery] = useState("");
  const [debouncedSearch, setDebouncedSearch] = useState("");
  const [showFilters, setShowFilters] = useState(false);
  const [selectedType, setSelectedType] = useState("all");
  const [selectedStatus, setSelectedStatus] = useState("all");
  const [selectedQuorum, setSelectedQuorum] = useState("all");
  const [selectedTime, setSelectedTime] = useState("all");
  const [page, setPage] = useState(1);

  // Debounce search query
  useEffect(() => {
    const timer = setTimeout(() => {
      setDebouncedSearch(searchQuery);
    }, 300);

    return () => clearTimeout(timer);
  }, [searchQuery]);

  // A narrower server query starts again from its first page.
  useEffect(() => {
    setPage(1);
  }, [debouncedSearch, selectedType, selectedStatus]);

  // Fetch proposals from API with debounced search
  const proposalsQuery = api.governance.getAll.useQuery({
    search: debouncedSearch || undefined,
    type:
      selectedType !== "all"
        ? (selectedType as
            | "Treasury"
            | "Governance"
            | "Strategic"
            | "Operational"
            | "Emergency"
            | "Constitutional"
            | "Token")
        : undefined,
    status:
      selectedStatus !== "all"
        ? (selectedStatus as
            | "Draft"
            | "Active"
            | "Passed"
            | "Rejected"
            | "Executed"
            | "Expired"
            | "Cancelled")
        : undefined,
    limit: PROPOSALS_PER_PAGE,
    page,
  });
  const proposalsResult = proposalsQuery.data;
  const proposalsError = proposalsQuery.error;
  const isLoading = proposalsQuery.isLoading;
  const totalPages = proposalsResult?.totalPages ?? 0;

  // Transform API proposals to display format
  const proposals = (proposalsResult?.items || []).map((proposal) =>
    transformProposal(proposal as ProposalWithRelations),
  );

  // Filter proposals based on client-side criteria (tab, quorum, time)
  const filteredProposals = proposals.filter((prop) => {
    // Tab filter
    if (activeTab === "active" && prop.status !== "Active") return false;
    if (
      activeTab === "passed" &&
      prop.status !== "Passed" &&
      prop.status !== "Executed"
    )
      return false;
    if (
      activeTab === "rejected" &&
      prop.status !== "Rejected" &&
      prop.status !== "Expired"
    )
      return false;

    // Quorum filter
    if (selectedQuorum !== "all") {
      const quorumReached = prop.quorumReached;
      if (selectedQuorum === "reached" && !quorumReached) return false;
      if (selectedQuorum === "not-reached" && quorumReached) return false;
    }

    // Time filter
    if (selectedTime !== "all" && prop.status === "Active") {
      const now = new Date();
      const endTime = new Date(prop.votingEnds);
      const hoursRemaining =
        (endTime.getTime() - now.getTime()) / (1000 * 60 * 60);

      if (selectedTime === "day" && hoursRemaining > 24) return false;
      if (selectedTime === "week" && hoursRemaining > 168) return false;
    }

    return true;
  });

  const hasActiveFilters =
    searchQuery ||
    selectedType !== "all" ||
    selectedStatus !== "all" ||
    selectedQuorum !== "all" ||
    selectedTime !== "all";

  // Tab scope counts as a filter here too: "Clear filters" resets it.
  const isFiltered = Boolean(hasActiveFilters) || activeTab !== "all";

  const clearFilters = () => {
    setActiveTab("all");
    setSearchQuery("");
    setSelectedType("all");
    setSelectedStatus("all");
    setSelectedQuorum("all");
    setSelectedTime("all");
  };

  const activeFilterCount =
    (selectedType !== "all" ? 1 : 0) +
    (selectedStatus !== "all" ? 1 : 0) +
    (selectedQuorum !== "all" ? 1 : 0) +
    (selectedTime !== "all" ? 1 : 0);

  // Stats for sidebar
  const stats = {
    total: filteredProposals.length,
    active: filteredProposals.filter((p) => p.status === "Active").length,
    passed: filteredProposals.filter(
      (p) => p.status === "Passed" || p.status === "Executed",
    ).length,
    totalVotes: filteredProposals.reduce((sum, p) => sum + p.totalVotes, 0),
  };

  // Active proposals among the records returned by this query.
  const activeProposalsInView = filteredProposals
    .filter((p) => p.status === "Active")
    .slice(0, 3);

  // Filter-caused emptiness gets "Clear filters"; otherwise the proposal list is empty for now.
  const emptyCopy = isFiltered
    ? {
        title: "No matches",
        action: (
          <Button variant="outline" onClick={clearFilters}>
            Clear filters
          </Button>
        ),
      }
    : {
        title: "No proposals yet",
        action: (
          <Button variant="outline" asChild>
            <Link href="/projects">Browse projects</Link>
          </Button>
        ),
      };

  return (
    <FeedLayout
      sidebar={
        <>
          {/* Stats */}
          <Card>
            <CardHeader className="pb-3">
              <CardTitle className="flex items-center gap-2 text-base">
                <Sparkles className="text-neon-yellow size-4" />
                This view
              </CardTitle>
            </CardHeader>
            <CardContent className="space-y-3">
              <div className="flex justify-between">
                <span className="text-muted-foreground text-sm">Proposals</span>
                <span className="text-foreground font-medium">
                  {proposalsError ? "—" : stats.total}
                </span>
              </div>
              <div className="flex justify-between">
                <span className="text-muted-foreground text-sm">Active</span>
                <span className="text-neon font-medium">
                  {proposalsError ? "—" : stats.active}
                </span>
              </div>
              <div className="flex justify-between">
                <span className="text-muted-foreground text-sm">Passed</span>
                <span className="text-neon-green font-medium">
                  {proposalsError ? "—" : stats.passed}
                </span>
              </div>
              <div className="flex justify-between">
                <span className="text-muted-foreground text-sm">Votes</span>
                <span className="text-foreground font-medium">
                  {proposalsError ? "—" : stats.totalVotes}
                </span>
              </div>
            </CardContent>
          </Card>

          {/* Active proposals among visible results */}
          <Card>
            <CardHeader className="pb-3">
              <CardTitle className="flex items-center gap-2 text-base">
                <Timer className="text-warning size-4" />
                Voting now
              </CardTitle>
            </CardHeader>
            <CardContent className="space-y-4">
              {activeProposalsInView.map((proposal) => (
                <Link
                  key={proposal.id}
                  href={`/governance/${proposal.id}`}
                  className="block"
                >
                  <p className="text-foreground hover:text-primary line-clamp-1 text-sm font-medium transition-colors">
                    {proposal.title}
                  </p>
                  <div className="text-muted-foreground mt-1 flex items-center gap-2 text-xs">
                    <Badge
                      variant={typeVariants[proposal.type] ?? "secondary"}
                      size="sm"
                    >
                      {proposalTypeLabel(proposal.type)}
                    </Badge>
                    <span className="text-warning">
                      {formatTimeRemaining(proposal.votingEnds)}
                    </span>
                  </div>
                </Link>
              ))}
            </CardContent>
          </Card>

          {/* Proposal Types */}
          <Card>
            <CardHeader className="pb-3">
              <CardTitle className="flex items-center gap-2 text-base">
                <Filter className="text-neon-pink size-4" />
                Proposal Types
              </CardTitle>
            </CardHeader>
            <CardContent className="flex flex-wrap gap-2">
              {Object.keys(typeVariants).map((type) => (
                <button
                  key={type}
                  type="button"
                  aria-pressed={selectedType === type}
                  onClick={() =>
                    setSelectedType(selectedType === type ? "all" : type)
                  }
                  className="focus-visible:ring-ring min-h-11 focus-visible:ring-2 focus-visible:outline-none"
                >
                  <Badge
                    variant={typeVariants[type]}
                    size="sm"
                    className="cursor-pointer hover:opacity-80"
                  >
                    {proposalTypeFilterLabel(type)}
                  </Badge>
                </button>
              ))}
            </CardContent>
          </Card>

          {/* Footer */}
          <div className="text-muted-foreground px-2 text-xs">
            <p>&copy; 2026 ArdaNova</p>
          </div>
        </>
      }
    >
      <PageFrame variant="canvas" className="space-y-4 px-4 pt-4">
        <PageHeader
          title="Governance"
          actions={
            <Button asChild>
              <Link href="/governance/create">Start a proposal</Link>
            </Button>
          }
        />

        <FilterBar
          trailing={
            isFiltered ? (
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
            <label htmlFor="governance-search" className="sr-only">
              Search proposals
            </label>
            <Search
              aria-hidden="true"
              className="text-muted-foreground absolute top-1/2 left-3 size-4 -translate-y-1/2"
            />
            <input
              type="text"
              id="governance-search"
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
              placeholder="Search proposals..."
              className="bg-card border-border text-foreground placeholder:text-muted-foreground focus:border-primary focus-visible:ring-ring w-full border-2 py-2 pr-4 pl-10 text-sm focus-visible:ring-2 focus-visible:outline-none"
            />
          </div>
          <Button
            variant={showFilters ? "neon" : "outline"}
            size="sm"
            onClick={() => setShowFilters(!showFilters)}
            aria-expanded={showFilters}
            aria-controls="governance-filters"
            className="gap-1.5"
          >
            <SlidersHorizontal className="size-4" />
            Filters
            {activeFilterCount > 0 && !showFilters && (
              <Badge variant="neon" size="sm" className="ml-1">
                {activeFilterCount}
              </Badge>
            )}
          </Button>
          {searchQuery ? (
            <FilterChip
              label={`Search: ${searchQuery}`}
              onClear={() => setSearchQuery("")}
            />
          ) : null}
          {selectedType !== "all" ? (
            <FilterChip
              label={proposalTypeFilterLabel(selectedType)}
              onClear={() => setSelectedType("all")}
            />
          ) : null}
          {selectedStatus !== "all" ? (
            <FilterChip
              label={labelFor(proposalStatusFilters, selectedStatus)}
              onClear={() => setSelectedStatus("all")}
            />
          ) : null}
          {selectedQuorum !== "all" ? (
            <FilterChip
              label={labelFor(quorumFilters, selectedQuorum)}
              onClear={() => setSelectedQuorum("all")}
            />
          ) : null}
          {selectedTime !== "all" ? (
            <FilterChip
              label={labelFor(timeFilters, selectedTime)}
              onClear={() => setSelectedTime("all")}
            />
          ) : null}
        </FilterBar>

        {/* Expanded Filters */}
        {showFilters && (
          <div
            id="governance-filters"
            className="border-border grid grid-cols-1 gap-3 border-2 p-4 sm:grid-cols-2"
          >
            {/* Type Filter */}
            <div>
              <label
                htmlFor="governance-type-filter"
                className="text-muted-foreground mb-1.5 block text-xs"
              >
                Proposal Type
              </label>
              <select
                id="governance-type-filter"
                value={selectedType}
                onChange={(e) => setSelectedType(e.target.value)}
                className="bg-card border-border text-foreground focus:border-primary focus-visible:ring-ring min-h-11 w-full cursor-pointer appearance-none border-2 px-3 py-2 text-sm focus-visible:ring-2 focus-visible:outline-none"
              >
                {proposalTypeFilters.map((filter) => (
                  <option key={filter.id} value={filter.id}>
                    {filter.label}
                  </option>
                ))}
              </select>
            </div>

            {/* Status Filter */}
            <div>
              <label
                htmlFor="governance-status-filter"
                className="text-muted-foreground mb-1.5 block text-xs"
              >
                Status
              </label>
              <select
                id="governance-status-filter"
                value={selectedStatus}
                onChange={(e) => setSelectedStatus(e.target.value)}
                className="bg-card border-border text-foreground focus:border-primary focus-visible:ring-ring min-h-11 w-full cursor-pointer appearance-none border-2 px-3 py-2 text-sm focus-visible:ring-2 focus-visible:outline-none"
              >
                {proposalStatusFilters.map((filter) => (
                  <option key={filter.id} value={filter.id}>
                    {filter.label}
                  </option>
                ))}
              </select>
            </div>

            {/* Quorum Filter */}
            <div>
              <label
                htmlFor="governance-quorum-filter"
                className="text-muted-foreground mb-1.5 block text-xs"
              >
                Quorum Status
              </label>
              <select
                id="governance-quorum-filter"
                value={selectedQuorum}
                onChange={(e) => setSelectedQuorum(e.target.value)}
                className="bg-card border-border text-foreground focus:border-primary focus-visible:ring-ring min-h-11 w-full cursor-pointer appearance-none border-2 px-3 py-2 text-sm focus-visible:ring-2 focus-visible:outline-none"
              >
                {quorumFilters.map((filter) => (
                  <option key={filter.id} value={filter.id}>
                    {filter.label}
                  </option>
                ))}
              </select>
            </div>

            {/* Time Filter */}
            <div>
              <label
                htmlFor="governance-time-filter"
                className="text-muted-foreground mb-1.5 block text-xs"
              >
                Time Period
              </label>
              <select
                id="governance-time-filter"
                value={selectedTime}
                onChange={(e) => setSelectedTime(e.target.value)}
                className="bg-card border-border text-foreground focus:border-primary focus-visible:ring-ring min-h-11 w-full cursor-pointer appearance-none border-2 px-3 py-2 text-sm focus-visible:ring-2 focus-visible:outline-none"
              >
                {timeFilters.map((filter) => (
                  <option key={filter.id} value={filter.id}>
                    {filter.label}
                  </option>
                ))}
              </select>
            </div>
          </div>
        )}

        {/* Tabs */}
        <div
          className="border-border -mx-4 flex overflow-x-auto border-b-2"
          role="tablist"
          aria-label="Proposal scope"
          onKeyDown={handleTabListKeyDown}
        >
          {governanceTabs.map((tab) => {
            return (
              <button
                key={tab.id}
                type="button"
                onClick={() => setActiveTab(tab.id)}
                role="tab"
                id={`governance-tab-${tab.id}`}
                aria-selected={activeTab === tab.id}
                aria-controls={`governance-panel-${tab.id}`}
                tabIndex={activeTab === tab.id ? 0 : -1}
                aria-label={tab.label}
                className={cn(
                  "relative flex min-h-11 min-w-24 flex-1 items-center justify-center gap-2 px-3 py-3 text-sm font-medium whitespace-nowrap transition-colors",
                  activeTab === tab.id
                    ? "text-primary"
                    : "text-muted-foreground hover:text-foreground hover:bg-card",
                )}
              >
                <span className="hidden sm:inline">{tab.label}</span>
                {activeTab === tab.id && (
                  <span className="bg-primary absolute right-0 bottom-0 left-0 h-0.5" />
                )}
              </button>
            );
          })}
        </div>
      </PageFrame>

      {/* Proposals Feed */}
      <div
        className="px-4"
        role="tabpanel"
        id={`governance-panel-${activeTab}`}
        aria-labelledby={`governance-tab-${activeTab}`}
      >
        <QueryRegion
          query={proposalsQuery}
          label="proposals"
          isEmpty={() => filteredProposals.length === 0}
          empty={emptyCopy}
        >
          {() => (
            <div className="-mx-4">
              {filteredProposals.map((proposal) => (
                <article
                  key={proposal.id}
                  className="border-border bg-card hover:bg-card/80 border-b-2 transition-colors"
                >
                  <div className="p-4">
                    {/* Header */}
                    <div className="flex items-start gap-3">
                      <Link
                        href={`/dashboard/profile/${proposal.creator.id}`}
                        className="shrink-0"
                        aria-label={`View ${proposal.creator.name}'s profile`}
                      >
                        <Avatar className="border-border hover:border-primary size-10 border-2 transition-colors">
                          <AvatarImage src={proposal.creator.avatar} />
                          <AvatarFallback>
                            {proposal.creator.name.charAt(0)}
                          </AvatarFallback>
                        </Avatar>
                      </Link>

                      <div className="min-w-0 flex-1">
                        <div className="flex flex-wrap items-center gap-2">
                          <Link
                            href={`/dashboard/profile/${proposal.creator.id}`}
                            className="text-foreground hover:text-primary font-medium transition-colors"
                          >
                            {proposal.creator.name}
                          </Link>
                          <span className="text-muted-foreground text-sm">
                            ·
                          </span>
                          {proposal.project.slug ? (
                            <Link
                              href={`/projects/${proposal.project.slug}`}
                              className="text-muted-foreground hover:text-primary text-sm transition-colors"
                            >
                              {proposal.project.name}
                            </Link>
                          ) : (
                            <span className="text-muted-foreground text-sm">
                              {proposal.project.name}
                            </span>
                          )}
                          <span className="text-muted-foreground text-sm">
                            ·
                          </span>
                          <span className="text-muted-foreground text-sm">
                            {formatRelativeTime(proposal.createdAt)}
                          </span>
                        </div>
                        <p className="text-muted-foreground mt-0.5 text-sm">
                          created a proposal
                        </p>
                      </div>

                      <div className="flex items-center gap-2">
                        <Badge
                          variant={typeVariants[proposal.type] ?? "secondary"}
                          size="sm"
                        >
                          {proposalTypeLabel(proposal.type)}
                        </Badge>
                        <StateBadge
                          tone={proposalStateTone(
                            proposal.status,
                            proposal.votingEnds,
                            Date.now(),
                          )}
                        >
                          {proposal.status}
                        </StateBadge>
                      </div>
                    </div>

                    {/* Proposal Content */}
                    <Link
                      href={`/governance/${proposal.id}`}
                      className="mt-3 block pl-13"
                    >
                      <h3 className="text-foreground hover:text-primary text-lg font-semibold transition-colors">
                        {proposal.title}
                      </h3>
                      <p className="text-foreground mt-2 line-clamp-2">
                        {proposal.description}
                      </p>

                      {/* Voting Results */}
                      <div className="mt-4 space-y-2">
                        {proposal.options.map((option, i) => (
                          <div key={i} className="space-y-1">
                            <div className="flex items-center justify-between text-sm">
                              <div className="flex items-center gap-2">
                                {option.label === "For" && (
                                  <ThumbsUp className="text-neon-green size-3" />
                                )}
                                {option.label === "Against" && (
                                  <ThumbsDown className="text-destructive size-3" />
                                )}
                                <span className="text-foreground">
                                  {option.label}
                                </span>
                              </div>
                              <span className="text-muted-foreground">
                                {option.percentage}%
                              </span>
                            </div>
                            <Progress
                              value={option.percentage}
                              variant={
                                option.label === "For"
                                  ? "success"
                                  : option.label === "Against"
                                    ? "warning"
                                    : "default"
                              }
                              className="h-2"
                            />
                          </div>
                        ))}
                      </div>

                      {/* Meta Info */}
                      <div className="text-muted-foreground mt-4 flex flex-wrap items-center gap-4 text-sm">
                        <div className="flex items-center gap-1">
                          <Users className="size-4" />
                          <span>
                            {proposal.totalVotes} votes ·{" "}
                            {proposal.eligibleMembers} members can vote
                          </span>
                        </div>
                        <div className="flex items-center gap-1">
                          <Scale className="size-4" />
                          <span>
                            {proposal.eligibleMembers > 0
                              ? `Quorum: ${proposal.totalVotes} of ${proposal.votesNeededForQuorum} members${proposal.quorumReached ? " (reached)" : ""}`
                              : "Quorum: no confirmed members yet"}
                          </span>
                        </div>
                        {proposal.status === "Active" && (
                          <div className="text-warning flex items-center gap-1">
                            <Timer className="size-4" />
                            <span>
                              {formatTimeRemaining(proposal.votingEnds)}
                            </span>
                          </div>
                        )}
                      </div>
                    </Link>

                    <div className="mt-4 flex justify-end pl-13">
                      <Button variant="outline" size="sm" asChild>
                        <Link href={`/governance/${proposal.id}`}>
                          Open proposal
                          <ArrowUpRight className="ml-2 size-4" />
                        </Link>
                      </Button>
                    </div>
                  </div>
                </article>
              ))}
              {totalPages > 1 && (
                <nav
                  aria-label="Proposal pages"
                  className="flex items-center justify-between gap-2 px-4 py-4"
                >
                  <Button
                    variant="outline"
                    size="sm"
                    disabled={page <= 1 || isLoading}
                    onClick={() =>
                      setPage((current) => Math.max(1, current - 1))
                    }
                  >
                    Previous
                  </Button>
                  <span className="text-muted-foreground text-sm">
                    Page {page} of {totalPages}
                    {proposalsResult?.totalCount
                      ? ` · ${proposalsResult.totalCount} proposals`
                      : ""}
                  </span>
                  <Button
                    variant="outline"
                    size="sm"
                    disabled={page >= totalPages || isLoading}
                    onClick={() =>
                      setPage((current) => Math.min(totalPages, current + 1))
                    }
                  >
                    Next
                  </Button>
                </nav>
              )}
            </div>
          )}
        </QueryRegion>
      </div>
    </FeedLayout>
  );
}
