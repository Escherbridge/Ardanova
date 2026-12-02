"use client";

import { Suspense, useState } from "react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import {
  Plus,
  ArrowUpRight,
  Sparkles,
  TrendingUp,
  DollarSign,
  MapPin,
  Calendar,
  Users,
} from "lucide-react";

import { Button } from "~/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "~/components/ui/card";
import { Badge } from "~/components/ui/badge";
import { EmptyState } from "~/components/ui/empty-state";
import { FilterChip } from "~/components/ui/filter-bar";
import {
  FeedFilterSelect,
  FeedFilterToolbar,
} from "~/components/feed/feed-filter-toolbar";
import { FeedBylineDot, FeedItemCard } from "~/components/feed/feed-item-card";
import { PageFrame } from "~/components/ui/page-frame";
import { PageHeader } from "~/components/ui/page-header";
import { QueryRegion } from "~/components/ui/query-region";
import { cn, daysUntilDateOnly } from "~/lib/utils";
import { handleTabListKeyDown } from "~/lib/accessibility";
import { FeedLayout } from "~/components/layouts/feed-layout";
import { SkillPicker } from "~/components/skills/skill-picker";
import type { SelectedSkill } from "~/lib/contracts/skill-contract";
import { api } from "~/trpc/react";
import { GeoFilterBar } from "~/components/geo/geo-filter-bar";
import { DiscoveryMap } from "~/components/geo/place-map";
import { useGeoFilter } from "~/components/geo/use-geo-filter";
import { pinsFromItems } from "~/lib/geo/map-features";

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
  const diffDays = daysUntilDateOnly(deadline);
  return diffDays !== null && diffDays < 3 && diffDays >= 0;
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
  const diffDay = daysUntilDateOnly(dateString);
  if (diffDay === null) return "Open";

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

/** `useSearchParams` needs a Suspense boundary to prerender. */
export default function OpportunitiesPage() {
  return (
    <Suspense fallback={null}>
      <OpportunitiesBrowser />
    </Suspense>
  );
}

/** A slug from `?skillSlug=` has no label yet; show it readable until the picker supplies one. */
function skillFromSlug(slug: string | null): SelectedSkill | null {
  return slug ? { slug, label: slug.replace(/-/g, " ") } : null;
}

function OpportunitiesBrowser() {
  const [activeTab, setActiveTab] = useState("all");
  const [searchQuery, setSearchQuery] = useState("");
  const [showFilters, setShowFilters] = useState(false);
  const [selectedType, setSelectedType] = useState("all");
  const searchParams = useSearchParams();
  const [selectedSkill, setSelectedSkill] = useState<SelectedSkill | null>(() =>
    skillFromSlug(searchParams?.get("skillSlug") ?? null),
  );
  const [selectedCompensation, setSelectedCompensation] = useState("all");
  const [selectedLocation, setSelectedLocation] = useState("all");
  const [selectedOrigin, setSelectedOrigin] = useState("all");

  // Fetch opportunities from API
  const geo = useGeoFilter();
  const opportunitiesQuery = api.opportunity.getAll.useQuery({
    ...geo.input,
    limit: 100,
    skillSlug: selectedSkill?.slug,
  });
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
    selectedSkill !== null ||
    selectedCompensation !== "all" ||
    selectedLocation !== "all" ||
    selectedOrigin !== "all";

  const clearFilters = () => {
    setActiveTab("all");
    setSearchQuery("");
    setSelectedType("all");
    setSelectedSkill(null);
    setSelectedCompensation("all");
    setSelectedLocation("all");
    setSelectedOrigin("all");
  };

  const activeFilterCount =
    (selectedType !== "all" ? 1 : 0) +
    (selectedSkill ? 1 : 0) +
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
            <FeedFilterToolbar
              idPrefix="opportunities"
              searchLabel="Search opportunities"
              query={searchQuery}
              onQueryChange={setSearchQuery}
              expanded={showFilters}
              onExpandedChange={setShowFilters}
              activeFilterCount={activeFilterCount}
              isFiltered={Boolean(hasActiveFilters)}
              onClearAll={clearFilters}
              chips={
                <>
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
                  {selectedSkill && (
                    <FilterChip
                      label={selectedSkill.label}
                      onClear={() => setSelectedSkill(null)}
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
                        originFilters.find((f) => f.id === selectedOrigin)
                          ?.label ?? selectedOrigin
                      }
                      onClear={() => setSelectedOrigin("all")}
                    />
                  )}
                </>
              }
            >
              <FeedFilterSelect
                id="opportunities-type-filter"
                label="Job Type"
                value={selectedType}
                onChange={setSelectedType}
                options={typeFilters}
              />
              <div className="min-w-48">
                <label
                  htmlFor="opportunities-skill-filter"
                  className="text-muted-foreground mb-1.5 block text-xs"
                >
                  Required Skill
                </label>
                <SkillPicker
                  id="opportunities-skill-filter"
                  value={selectedSkill ? [selectedSkill] : []}
                  onChange={(next) =>
                    setSelectedSkill(next[next.length - 1] ?? null)
                  }
                  maxSelected={2}
                  allowCustom={false}
                  showChips={false}
                />
              </div>
              <FeedFilterSelect
                id="opportunities-origin-filter"
                label="Origin"
                value={selectedOrigin}
                onChange={setSelectedOrigin}
                options={originFilters}
              />
              <FeedFilterSelect
                id="opportunities-budget-filter"
                label="Budget Range"
                value={selectedCompensation}
                onChange={setSelectedCompensation}
                options={compensationFilters}
              />
              <FeedFilterSelect
                id="opportunities-location-filter"
                label="Location"
                value={selectedLocation}
                onChange={setSelectedLocation}
                options={locationFilters}
              />
            </FeedFilterToolbar>
          </div>
          <GeoFilterBar
            filter={geo.filter}
            onFilterChange={geo.setFilter}
            view={geo.view}
            onViewChange={geo.setView}
          />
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
          {geo.view === "map" ? (
            <DiscoveryMap
              pins={pinsFromItems(filteredOpportunities, (opp) => ({
                id: opp.id,
                title: opp.title,
                href: `/opportunities/${opp.slug}`,
                place: opp.place,
              }))}
            />
          ) : (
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
                      <FeedItemCard
                        key={opp.id}
                        author={{
                          name: posterName,
                          href: `/dashboard/profile/${opp.posterId}`,
                          image: posterImage,
                        }}
                        byline={
                          <>
                            <FeedBylineDot />
                            <span className="text-muted-foreground text-sm">
                              {formatRelativeTime(opp.createdAt)}
                            </span>
                          </>
                        }
                        badges={
                          <>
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
                          </>
                        }
                        title={opp.title}
                        href={`/opportunities/${opp.slug}`}
                        summary={opp.description}
                        chips={skillsList.map((skill, i) => (
                          <Badge
                            key={i}
                            variant={skillVariants[skill] ?? "secondary"}
                            size="sm"
                          >
                            {skill}
                          </Badge>
                        ))}
                        meta={
                          <>
                            <div className="text-success flex items-center gap-1 font-medium">
                              <DollarSign className="size-4 shrink-0" />
                              <span>
                                {formatCompensation(
                                  opp.compensation,
                                  opp.compensationDetails,
                                )}
                              </span>
                            </div>
                            {(opp.location || opp.isRemote) && (
                              <div className="flex items-center gap-1">
                                <MapPin className="size-4 shrink-0" />
                                <span>
                                  {opp.isRemote ? "Remote" : opp.location}
                                </span>
                              </div>
                            )}
                            <div className="flex items-center gap-1">
                              <Calendar className="size-4 shrink-0" />
                              <span>{formatDeadline(opp.deadline)}</span>
                            </div>
                            <div className="flex items-center gap-1">
                              <Users className="size-4 shrink-0" />
                              <span>
                                {opp.applicationsCount || 0} applicants
                              </span>
                            </div>
                          </>
                        }
                        action={
                          <Button variant="outline" size="sm" asChild>
                            <Link href={`/opportunities/${opp.slug}`}>
                              View opportunity
                              <ArrowUpRight className="ml-2 size-4" />
                            </Link>
                          </Button>
                        }
                      />
                    );
                  })
                )
              }
            </QueryRegion>
          )}
        </div>
      </PageFrame>
    </FeedLayout>
  );
}
