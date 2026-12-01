"use client";

import { useState } from "react";
import Link from "next/link";
import {
  Search,
  Filter,
  Plus,
  ArrowUpRight,
  Sparkles,
  TrendingUp,
  DollarSign,
  MapPin,
  Calendar,
  Users,
  SlidersHorizontal,
  X,
} from "lucide-react";

import { Button } from "~/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "~/components/ui/card";
import { Badge } from "~/components/ui/badge";
import { Avatar, AvatarFallback, AvatarImage } from "~/components/ui/avatar";
import { EmptyState } from "~/components/ui/empty-state";
import { FilterBar, FilterChip } from "~/components/ui/filter-bar";
import { PageFrame } from "~/components/ui/page-frame";
import { PageHeader } from "~/components/ui/page-header";
import { QueryRegion } from "~/components/ui/query-region";
import { cn } from "~/lib/utils";
import { handleTabListKeyDown } from "~/lib/accessibility";
import { FeedLayout } from "~/components/layouts/feed-layout";
import { api } from "~/trpc/react";

// Feed tabs for opportunities
const opportunityTabs: { id: string; label: string }[] = [
  { id: "all", label: "All" },
  { id: "bounties", label: "Bounties" },
  { id: "tasks", label: "Task Bounties" },
  { id: "freelance", label: "Freelance" },
  { id: "roles", label: "Roles" },
];

// OpportunityType enum values (database-architecture.dbml) -> human label.
// Keep this in sync with OpportunityTypeSchema.ts.
const typeLabels: Record<string, string> = {
  GUILD_POSITION: "Guild Position",
  PROJECT_ROLE: "Project Role",
  TASK_BOUNTY: "Task Bounty",
  FREELANCE: "Freelance",
  MENTORSHIP: "Mentorship",
  COLLABORATION: "Collaboration",
};

// Type badge variants, keyed by OpportunityType enum value.
const typeVariants: Record<
  string,
  "neon" | "neon-pink" | "neon-green" | "neon-purple" | "warning" | "secondary"
> = {
  TASK_BOUNTY: "neon-green",
  FREELANCE: "neon",
  GUILD_POSITION: "neon-purple",
  PROJECT_ROLE: "neon-pink",
  MENTORSHIP: "warning",
  COLLABORATION: "secondary",
};

// Skill badge variants
const skillVariants: Record<
  string,
  "neon" | "neon-pink" | "neon-green" | "neon-purple" | "warning" | "secondary"
> = {
  React: "neon",
  TypeScript: "neon",
  "Node.js": "neon-green",
  Python: "neon-green",
  "UI/UX": "neon-pink",
  Design: "neon-pink",
  Solidity: "neon-purple",
  Web3: "neon-purple",
  Marketing: "warning",
  Writing: "secondary",
};

// Filter options. Values must equal OpportunityType enum values (P8-16):
// the dropdown used to offer "Bounty"/"Freelance"/"Contract"/… which never
// equal an enum member, so the filter always returned an empty list.
const typeFilters = [
  { id: "all", label: "All Types" },
  { id: "TASK_BOUNTY", label: typeLabels.TASK_BOUNTY },
  { id: "FREELANCE", label: typeLabels.FREELANCE },
  { id: "GUILD_POSITION", label: typeLabels.GUILD_POSITION },
  { id: "PROJECT_ROLE", label: typeLabels.PROJECT_ROLE },
  { id: "MENTORSHIP", label: typeLabels.MENTORSHIP },
  { id: "COLLABORATION", label: typeLabels.COLLABORATION },
];

const skillFilters = [
  { id: "all", label: "All Skills" },
  { id: "React", label: "React" },
  { id: "TypeScript", label: "TypeScript" },
  { id: "Node.js", label: "Node.js" },
  { id: "Python", label: "Python" },
  { id: "UI/UX", label: "UI/UX" },
  { id: "Solidity", label: "Solidity" },
  { id: "Web3", label: "Web3" },
  { id: "Marketing", label: "Marketing" },
];

const compensationFilters = [
  { id: "all", label: "Any Budget" },
  { id: "0-1000", label: "Under $1,000" },
  { id: "1000-5000", label: "$1,000 - $5,000" },
  { id: "5000-10000", label: "$5,000 - $10,000" },
  { id: "10000+", label: "Over $10,000" },
];

const locationFilters = [
  { id: "all", label: "All Locations" },
  { id: "Remote", label: "Remote" },
  { id: "US", label: "United States" },
  { id: "EU", label: "Europe" },
  { id: "Asia", label: "Asia" },
];

const originFilters = [
  { id: "all", label: "All Sources" },
  { id: "TASK_GENERATED", label: "Task Bounties" },
  { id: "TEAM_POSITION", label: "Team Positions" },
];

// Helper to check if opportunity is urgent
function isOpportunityUrgent(
  deadline?: string | null,
  status?: string | null,
): boolean {
  if (!deadline || status !== "OPEN") return false;
  const deadlineDate = new Date(deadline);
  const now = new Date();
  const diffMs = deadlineDate.getTime() - now.getTime();
  const diffDays = diffMs / (1000 * 60 * 60 * 24);
  return diffDays < 3 && diffDays >= 0;
}

function formatRelativeTime(dateString: string): string {
  const date = new Date(dateString);
  const now = new Date();
  const diffMs = now.getTime() - date.getTime();
  const diffDay = Math.floor(diffMs / (1000 * 60 * 60 * 24));

  if (diffDay === 0) return "Today";
  if (diffDay === 1) return "Yesterday";
  if (diffDay < 7) return `${diffDay}d ago`;
  return date.toLocaleDateString();
}

function formatDeadline(dateString?: string | null): string {
  if (!dateString) return "Open";
  const date = new Date(dateString);
  const now = new Date();
  const diffMs = date.getTime() - now.getTime();
  const diffDay = Math.floor(diffMs / (1000 * 60 * 60 * 24));

  if (diffDay < 0) return "Expired";
  if (diffDay === 0) return "Today";
  if (diffDay === 1) return "Tomorrow";
  if (diffDay < 7) return `${diffDay} days left`;
  return `${Math.floor(diffDay / 7)} weeks left`;
}

function formatCompensation(
  amount?: number | null,
  details?: string | null,
): string {
  if (!amount) return "Negotiable";
  const formatted =
    amount >= 1000
      ? `$${(amount / 1000).toFixed(amount % 1000 === 0 ? 0 : 1)}k`
      : `$${amount}`;
  if (details === "hourly") return `${formatted}/hr`;
  if (details === "yearly") return `${formatted}/yr`;
  return formatted;
}

export default function OpportunitiesPage() {
  const [activeTab, setActiveTab] = useState("all");
  const [searchQuery, setSearchQuery] = useState("");
  const [showFilters, setShowFilters] = useState(false);
  const [selectedType, setSelectedType] = useState("all");
  const [selectedSkill, setSelectedSkill] = useState("all");
  const [selectedCompensation, setSelectedCompensation] = useState("all");
  const [selectedLocation, setSelectedLocation] = useState("all");
  const [selectedOrigin, setSelectedOrigin] = useState("all");

  // Fetch opportunities from API
  const opportunitiesQuery = api.opportunity.getAll.useQuery({ limit: 100 });
  const opportunitiesResult = opportunitiesQuery.data;
  const opportunitiesError = opportunitiesQuery.error;
  const allOpportunities = opportunitiesResult?.items ?? [];

  // Filter opportunities based on all criteria
  const filteredOpportunities = allOpportunities.filter((opp) => {
    // Tab filter — values match OpportunityType enum members (P8-16).
    // "bounties" is the type (TASK_BOUNTY); "tasks" is the origin
    // (TASK_GENERATED) — a bounty can be posted directly too, so these
    // are two different, correct dimensions, not duplicates.
    if (activeTab === "bounties" && opp.type !== "TASK_BOUNTY") return false;
    if (activeTab === "tasks" && opp.origin !== "TASK_GENERATED") return false;
    if (activeTab === "freelance" && opp.type !== "FREELANCE") return false;
    if (
      activeTab === "roles" &&
      opp.type !== "GUILD_POSITION" &&
      opp.type !== "PROJECT_ROLE"
    )
      return false;

    // Search query
    if (searchQuery) {
      const query = searchQuery.toLowerCase();
      const matchesTitle = opp.title.toLowerCase().includes(query);
      const matchesDescription = opp.description.toLowerCase().includes(query);
      const skillsList = opp.skills
        ? opp.skills.split(",").map((s) => s.trim())
        : [];
      const matchesSkills = skillsList.some((s) =>
        s.toLowerCase().includes(query),
      );
      if (!matchesTitle && !matchesDescription && !matchesSkills) return false;
    }

    // Type filter
    if (selectedType !== "all" && opp.type !== selectedType) return false;

    // Skill filter
    if (selectedSkill !== "all") {
      const skillsList = opp.skills
        ? opp.skills.split(",").map((s) => s.trim())
        : [];
      if (!skillsList.includes(selectedSkill)) return false;
    }

    // Origin filter
    if (selectedOrigin !== "all" && opp.origin !== selectedOrigin) return false;

    // Compensation filter
    if (selectedCompensation !== "all" && opp.compensation) {
      const amount = opp.compensation;
      if (selectedCompensation === "0-1000" && amount >= 1000) return false;
      if (
        selectedCompensation === "1000-5000" &&
        (amount < 1000 || amount >= 5000)
      )
        return false;
      if (
        selectedCompensation === "5000-10000" &&
        (amount < 5000 || amount >= 10000)
      )
        return false;
      if (selectedCompensation === "10000+" && amount < 10000) return false;
    }

    // Location filter
    if (selectedLocation !== "all") {
      if (selectedLocation === "Remote" && !opp.isRemote) return false;
      if (
        selectedLocation === "US" &&
        opp.location &&
        !opp.location.includes("CA") &&
        !opp.location.includes("NY") &&
        !opp.location.includes("US")
      )
        return false;
    }

    return true;
  });

  const hasActiveFilters =
    searchQuery ||
    selectedType !== "all" ||
    selectedSkill !== "all" ||
    selectedCompensation !== "all" ||
    selectedLocation !== "all" ||
    selectedOrigin !== "all";

  const clearFilters = () => {
    setActiveTab("all");
    setSearchQuery("");
    setSelectedType("all");
    setSelectedSkill("all");
    setSelectedCompensation("all");
    setSelectedLocation("all");
    setSelectedOrigin("all");
  };

  const activeFilterCount =
    (selectedType !== "all" ? 1 : 0) +
    (selectedSkill !== "all" ? 1 : 0) +
    (selectedCompensation !== "all" ? 1 : 0) +
    (selectedLocation !== "all" ? 1 : 0) +
    (selectedOrigin !== "all" ? 1 : 0);

  // Stats for sidebar
  const stats = {
    total: filteredOpportunities.length,
    bounties: filteredOpportunities.filter((o) => o.type === "TASK_BOUNTY")
      .length,
    taskBounties: filteredOpportunities.filter(
      (o) => o.origin === "TASK_GENERATED",
    ).length,
    totalApplicants: filteredOpportunities.reduce(
      (sum, o) => sum + (o.applicationsCount || 0),
      0,
    ),
  };

  // Most active opportunities among the records returned by this query.
  const mostActiveOpportunitiesInView = [...filteredOpportunities]
    .sort((a, b) => (b.applicationsCount || 0) - (a.applicationsCount || 0))
    .slice(0, 3);

  return (
    <FeedLayout
      sidebar={
        <>
          {/* Stats */}
          <Card>
            <CardHeader className="pb-3">
              <CardTitle className="flex items-center gap-2 text-base">
                <Sparkles className="text-warning size-4" />
                This view
              </CardTitle>
            </CardHeader>
            <CardContent className="space-y-3">
              <div className="flex justify-between">
                <span className="text-muted-foreground text-sm">
                  Opportunities
                </span>
                <span className="text-foreground font-medium">
                  {opportunitiesError ? "—" : stats.total}
                </span>
              </div>
              <div className="flex justify-between">
                <span className="text-muted-foreground text-sm">Bounties</span>
                <span className="text-success font-medium">
                  {opportunitiesError ? "—" : stats.bounties}
                </span>
              </div>
              <div className="flex justify-between">
                <span className="text-muted-foreground text-sm">
                  From tasks
                </span>
                <span className="text-system font-medium">
                  {opportunitiesError ? "—" : stats.taskBounties}
                </span>
              </div>
              <div className="flex justify-between">
                <span className="text-muted-foreground text-sm">
                  Applications
                </span>
                <span className="text-foreground font-medium">
                  {opportunitiesError ? "—" : stats.totalApplicants}
                </span>
              </div>
            </CardContent>
          </Card>

          {/* Most active among visible results */}
          <Card>
            <CardHeader className="pb-3">
              <CardTitle className="flex items-center gap-2 text-base">
                <TrendingUp className="text-primary size-4" />
                Most active
              </CardTitle>
            </CardHeader>
            <CardContent className="space-y-4">
              {mostActiveOpportunitiesInView.map((opp) => (
                <Link
                  key={opp.id}
                  href={`/opportunities/${opp.slug}`}
                  className="block"
                >
                  <div className="mb-1 flex items-start justify-between">
                    <p className="text-foreground hover:text-primary line-clamp-1 text-sm font-medium transition-colors">
                      {opp.title}
                    </p>
                    <Badge
                      variant={
                        opp.type
                          ? (typeVariants[opp.type] ?? "secondary")
                          : "secondary"
                      }
                      size="sm"
                    >
                      {(opp.type && typeLabels[opp.type]) ?? "Opportunity"}
                    </Badge>
                  </div>
                  <div className="text-muted-foreground flex items-center gap-2 text-xs">
                    <span className="text-success font-medium">
                      {formatCompensation(
                        opp.compensation,
                        opp.compensationDetails,
                      )}
                    </span>
                    <span>·</span>
                    <span>{opp.applicationsCount || 0} applicants</span>
                  </div>
                </Link>
              ))}
            </CardContent>
          </Card>

          {/* Skills Filter */}
          <Card>
            <CardHeader className="pb-3">
              <CardTitle className="flex items-center gap-2 text-base">
                <Filter className="text-system size-4" />
                Skills
              </CardTitle>
            </CardHeader>
            <CardContent className="flex flex-wrap gap-2">
              {Object.keys(skillVariants).map((skill) => (
                <button
                  key={skill}
                  type="button"
                  aria-pressed={selectedSkill === skill}
                  onClick={() =>
                    setSelectedSkill(selectedSkill === skill ? "all" : skill)
                  }
                  className="focus-visible:ring-ring focus-visible:ring-2 focus-visible:outline-none"
                >
                  <Badge
                    variant={skillVariants[skill]}
                    size="sm"
                    className="cursor-pointer hover:opacity-80"
                  >
                    {skill}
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
      <PageFrame variant="canvas" className="space-y-0">
        {/* Header */}
        <div className="border-border bg-background relative z-10 border-b-2 px-4 pt-4 sm:px-6 sm:pt-6">
          <PageHeader
            title="Opportunities"
            actions={
              <Button asChild>
                <Link href="/opportunities/create">
                  <Plus className="size-4" />
                  Post opportunity
                </Link>
              </Button>
            }
          />

          {/* Search and filters */}
          <div className="pt-4 pb-3">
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
                ) : null
              }
            >
              <label className="relative block w-full sm:w-80">
                <span className="sr-only">Search opportunities</span>
                <Search className="text-muted-foreground absolute top-1/2 left-3 size-4 -translate-y-1/2" />
                <input
                  type="text"
                  id="opportunities-search"
                  value={searchQuery}
                  onChange={(e) => setSearchQuery(e.target.value)}
                  placeholder="Search opportunities..."
                  className="bg-card border-border text-foreground placeholder:text-muted-foreground focus-visible:outline-ring w-full border-2 py-2 pr-4 pl-10 text-sm focus-visible:outline-2"
                />
                {searchQuery && (
                  <button
                    type="button"
                    onClick={() => setSearchQuery("")}
                    aria-label="Clear opportunity search"
                    className="text-muted-foreground hover:text-foreground focus-visible:outline-ring absolute top-1/2 right-0 flex min-h-11 min-w-11 -translate-y-1/2 items-center justify-center focus-visible:outline-2"
                  >
                    <X className="size-4" />
                  </button>
                )}
              </label>
              <Button
                variant="outline"
                size="sm"
                onClick={() => setShowFilters(!showFilters)}
                aria-expanded={showFilters}
                aria-controls="opportunity-filters"
                className="gap-1.5"
              >
                <SlidersHorizontal className="size-4" />
                Filters
                {activeFilterCount > 0 && (
                  <Badge variant="secondary" size="sm" className="ml-1">
                    {activeFilterCount}
                  </Badge>
                )}
              </Button>
              {searchQuery && (
                <FilterChip
                  label={`Search: ${searchQuery}`}
                  onClear={() => setSearchQuery("")}
                />
              )}
              {selectedType !== "all" && (
                <FilterChip
                  label={
                    typeFilters.find((f) => f.id === selectedType)?.label ??
                    selectedType
                  }
                  onClear={() => setSelectedType("all")}
                />
              )}
              {selectedSkill !== "all" && (
                <FilterChip
                  label={
                    skillFilters.find((f) => f.id === selectedSkill)?.label ??
                    selectedSkill
                  }
                  onClear={() => setSelectedSkill("all")}
                />
              )}
              {selectedCompensation !== "all" && (
                <FilterChip
                  label={
                    compensationFilters.find(
                      (f) => f.id === selectedCompensation,
                    )?.label ?? selectedCompensation
                  }
                  onClear={() => setSelectedCompensation("all")}
                />
              )}
              {selectedLocation !== "all" && (
                <FilterChip
                  label={
                    locationFilters.find((f) => f.id === selectedLocation)
                      ?.label ?? selectedLocation
                  }
                  onClear={() => setSelectedLocation("all")}
                />
              )}
              {selectedOrigin !== "all" && (
                <FilterChip
                  label={
                    originFilters.find((f) => f.id === selectedOrigin)?.label ??
                    selectedOrigin
                  }
                  onClear={() => setSelectedOrigin("all")}
                />
              )}
            </FilterBar>
          </div>

          {/* Expanded Filters */}
          {showFilters && (
            <div
              id="opportunity-filters"
              className="border-border space-y-3 border-t px-4 pt-3 pb-4"
            >
              <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-3">
                {/* Type Filter */}
                <div>
                  <label
                    htmlFor="opportunities-type-filter"
                    className="text-muted-foreground mb-1.5 block text-xs"
                  >
                    Job Type
                  </label>
                  <select
                    id="opportunities-type-filter"
                    value={selectedType}
                    onChange={(e) => setSelectedType(e.target.value)}
                    className="bg-card border-border text-foreground focus-visible:outline-ring min-h-11 w-full cursor-pointer appearance-none border-2 px-3 py-2 text-sm focus-visible:outline-2"
                  >
                    {typeFilters.map((filter) => (
                      <option key={filter.id} value={filter.id}>
                        {filter.label}
                      </option>
                    ))}
                  </select>
                </div>

                {/* Skill Filter */}
                <div>
                  <label
                    htmlFor="opportunities-skill-filter"
                    className="text-muted-foreground mb-1.5 block text-xs"
                  >
                    Required Skill
                  </label>
                  <select
                    id="opportunities-skill-filter"
                    value={selectedSkill}
                    onChange={(e) => setSelectedSkill(e.target.value)}
                    className="bg-card border-border text-foreground focus-visible:outline-ring min-h-11 w-full cursor-pointer appearance-none border-2 px-3 py-2 text-sm focus-visible:outline-2"
                  >
                    {skillFilters.map((filter) => (
                      <option key={filter.id} value={filter.id}>
                        {filter.label}
                      </option>
                    ))}
                  </select>
                </div>

                {/* Origin Filter */}
                <div>
                  <label
                    htmlFor="opportunities-origin-filter"
                    className="text-muted-foreground mb-1.5 block text-xs"
                  >
                    Origin
                  </label>
                  <select
                    id="opportunities-origin-filter"
                    value={selectedOrigin}
                    onChange={(e) => setSelectedOrigin(e.target.value)}
                    className="bg-card border-border text-foreground focus-visible:outline-ring min-h-11 w-full cursor-pointer appearance-none border-2 px-3 py-2 text-sm focus-visible:outline-2"
                  >
                    {originFilters.map((filter) => (
                      <option key={filter.id} value={filter.id}>
                        {filter.label}
                      </option>
                    ))}
                  </select>
                </div>
              </div>

              <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                {/* Compensation Filter */}
                <div>
                  <label
                    htmlFor="opportunities-budget-filter"
                    className="text-muted-foreground mb-1.5 block text-xs"
                  >
                    Budget Range
                  </label>
                  <select
                    id="opportunities-budget-filter"
                    value={selectedCompensation}
                    onChange={(e) => setSelectedCompensation(e.target.value)}
                    className="bg-card border-border text-foreground focus-visible:outline-ring min-h-11 w-full cursor-pointer appearance-none border-2 px-3 py-2 text-sm focus-visible:outline-2"
                  >
                    {compensationFilters.map((filter) => (
                      <option key={filter.id} value={filter.id}>
                        {filter.label}
                      </option>
                    ))}
                  </select>
                </div>

                {/* Location Filter */}
                <div>
                  <label
                    htmlFor="opportunities-location-filter"
                    className="text-muted-foreground mb-1.5 block text-xs"
                  >
                    Location
                  </label>
                  <select
                    id="opportunities-location-filter"
                    value={selectedLocation}
                    onChange={(e) => setSelectedLocation(e.target.value)}
                    className="bg-card border-border text-foreground focus-visible:outline-ring min-h-11 w-full cursor-pointer appearance-none border-2 px-3 py-2 text-sm focus-visible:outline-2"
                  >
                    {locationFilters.map((filter) => (
                      <option key={filter.id} value={filter.id}>
                        {filter.label}
                      </option>
                    ))}
                  </select>
                </div>
              </div>
            </div>
          )}

          {/* Tabs */}
          <div
            className="border-border flex border-b-2"
            role="tablist"
            aria-label="Opportunity scope"
            onKeyDown={handleTabListKeyDown}
          >
            {opportunityTabs.map((tab) => {
              return (
                <button
                  key={tab.id}
                  type="button"
                  onClick={() => setActiveTab(tab.id)}
                  role="tab"
                  id={`opportunities-tab-${tab.id}`}
                  aria-selected={activeTab === tab.id}
                  aria-controls={`opportunities-panel-${tab.id}`}
                  tabIndex={activeTab === tab.id ? 0 : -1}
                  className={cn(
                    "focus-visible:outline-ring relative flex min-h-11 min-w-0 flex-1 items-center justify-center px-2 py-3 text-center text-sm leading-tight font-medium transition-colors focus-visible:outline-2 focus-visible:-outline-offset-2",
                    activeTab === tab.id
                      ? "text-primary"
                      : "text-muted-foreground hover:text-foreground hover:bg-card",
                  )}
                >
                  {tab.label}
                  {activeTab === tab.id && (
                    <span
                      aria-hidden="true"
                      className="bg-primary absolute right-0 bottom-0 left-0 h-0.5"
                    />
                  )}
                </button>
              );
            })}
          </div>
        </div>

        {/* Opportunities Feed */}
        <div
          role="tabpanel"
          id={`opportunities-panel-${activeTab}`}
          aria-labelledby={`opportunities-tab-${activeTab}`}
        >
          <QueryRegion
            query={opportunitiesQuery}
            label="opportunities"
            isEmpty={(result) => result.items.length === 0}
            empty={{
              title: hasActiveFilters ? "No matches" : "No opportunities yet",
              action: hasActiveFilters ? (
                <Button variant="outline" onClick={clearFilters}>
                  Clear filters
                </Button>
              ) : (
                <Button asChild>
                  <Link href="/opportunities/create">
                    <Plus className="size-4" />
                    Post opportunity
                  </Link>
                </Button>
              ),
            }}
          >
            {() =>
              filteredOpportunities.length === 0 ? (
                <EmptyState
                  title="No matches"
                  action={
                    <Button variant="outline" onClick={clearFilters}>
                      Clear filters
                    </Button>
                  }
                />
              ) : (
                filteredOpportunities.map((opp) => {
                  const skillsList = opp.skills
                    ? opp.skills.split(",").map((s) => s.trim())
                    : [];
                  const isUrgent = isOpportunityUrgent(
                    opp.deadline,
                    opp.status,
                  );
                  const posterName = opp.poster?.name ?? "Unknown";
                  const posterImage = opp.poster?.image ?? undefined;

                  return (
                    <article
                      key={opp.id}
                      className="border-border bg-card hover:bg-card/80 border-b-2 transition-colors"
                    >
                      <div className="p-4">
                        {/* Header */}
                        <div className="flex items-start gap-3">
                          <Link
                            href={`/dashboard/profile/${opp.posterId}`}
                            className="shrink-0"
                            aria-label={`View ${posterName}'s profile`}
                          >
                            <Avatar className="border-border hover:border-primary size-10 border-2 transition-colors">
                              <AvatarImage src={posterImage} />
                              <AvatarFallback>
                                {posterName.charAt(0)}
                              </AvatarFallback>
                            </Avatar>
                          </Link>

                          <div className="min-w-0 flex-1">
                            <div className="flex flex-wrap items-center gap-2">
                              <Link
                                href={`/dashboard/profile/${opp.posterId}`}
                                className="text-foreground hover:text-primary font-medium transition-colors"
                              >
                                {posterName}
                              </Link>
                              <span className="text-muted-foreground text-sm">
                                ·
                              </span>
                              <span className="text-muted-foreground text-sm">
                                {formatRelativeTime(opp.createdAt)}
                              </span>
                            </div>
                          </div>

                          <div className="flex items-center gap-2">
                            {isUrgent && (
                              <Badge variant="destructive" size="sm">
                                Urgent
                              </Badge>
                            )}
                            <Badge
                              variant={
                                opp.type
                                  ? (typeVariants[opp.type] ?? "secondary")
                                  : "secondary"
                              }
                              size="sm"
                            >
                              {(opp.type && typeLabels[opp.type]) ??
                                "Opportunity"}
                            </Badge>
                          </div>
                        </div>

                        {/* Opportunity Content */}
                        <Link
                          href={`/opportunities/${opp.slug}`}
                          className="mt-3 block pl-13"
                        >
                          <h3 className="text-foreground hover:text-primary text-lg font-semibold transition-colors">
                            {opp.title}
                          </h3>
                          <p className="text-foreground mt-2 line-clamp-2">
                            {opp.description}
                          </p>

                          {/* Skills */}
                          {skillsList.length > 0 && (
                            <div className="mt-3 flex flex-wrap gap-2">
                              {skillsList.map((skill, i) => (
                                <Badge
                                  key={i}
                                  variant={skillVariants[skill] ?? "secondary"}
                                  size="sm"
                                >
                                  {skill}
                                </Badge>
                              ))}
                            </div>
                          )}

                          {/* Meta Info */}
                          <div className="text-muted-foreground mt-3 flex flex-wrap items-center gap-4 text-sm">
                            <div className="text-success flex items-center gap-1 font-medium">
                              <DollarSign className="size-4" />
                              <span>
                                {formatCompensation(
                                  opp.compensation,
                                  opp.compensationDetails,
                                )}
                              </span>
                            </div>
                            {(opp.location || opp.isRemote) && (
                              <div className="flex items-center gap-1">
                                <MapPin className="size-4" />
                                <span>
                                  {opp.isRemote ? "Remote" : opp.location}
                                </span>
                              </div>
                            )}
                            <div className="flex items-center gap-1">
                              <Calendar className="size-4" />
                              <span>{formatDeadline(opp.deadline)}</span>
                            </div>
                            <div className="flex items-center gap-1">
                              <Users className="size-4" />
                              <span>
                                {opp.applicationsCount || 0} applicants
                              </span>
                            </div>
                          </div>
                        </Link>

                        <div className="mt-4 flex justify-end pl-13">
                          <Button variant="outline" size="sm" asChild>
                            <Link href={`/opportunities/${opp.slug}`}>
                              View opportunity
                              <ArrowUpRight className="ml-2 size-4" />
                            </Link>
                          </Button>
                        </div>
                      </div>
                    </article>
                  );
                })
              )
            }
          </QueryRegion>
        </div>
      </PageFrame>
    </FeedLayout>
  );
}
