"use client";

import { useEffect, useMemo, useState } from "react";
import Link from "next/link";
import {
  ChevronLeft,
  ChevronRight,
  Plus,
  RefreshCw,
  Users,
  Vote,
} from "lucide-react";

import { useListSocial } from "~/lib/feed/use-list-social";
import { api } from "~/trpc/react";
import { Badge } from "~/components/ui/badge";
import { Button } from "~/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "~/components/ui/card";
import { FeedCard } from "~/components/feed/feed-card";
import {
  FeedFilterSelect,
  FeedFilterToolbar,
} from "~/components/feed/feed-filter-toolbar";
import { projectCard } from "~/lib/feed/list-cards";
import { FeedLayout } from "~/components/layouts/feed-layout";
import { FilterChip } from "~/components/ui/filter-bar";
import { PageFrame } from "~/components/ui/page-frame";
import { PageHeader } from "~/components/ui/page-header";
import { QueryRegion } from "~/components/ui/query-region";
import { useEnumOptions } from "~/hooks/use-enum";
import type { Project } from "~/lib/api/ardanova/endpoints/projects";
import { handleTabListKeyDown } from "~/lib/accessibility";
import {
  isProjectStatus,
  isProjectType,
  PROJECT_STATUSES,
  type ProjectStatus,
  type ProjectType,
} from "~/lib/contracts/project-contract";
import { categoryLabel, projectTypeLabel } from "~/lib/taxonomy/labels";
import { cn } from "~/lib/utils";
import { GeoFilterBar } from "~/components/geo/geo-filter-bar";
import { DiscoveryMap } from "~/components/geo/place-map";
import { useGeoFilter } from "~/components/geo/use-geo-filter";
import { pinsFromItems } from "~/lib/geo/map-features";

const projectTabs = [
  { id: "all", label: "All" },
  { id: "active", label: "Recent activity" },
  { id: "newest", label: "Newest" },
  { id: "funded", label: "Funded" },
] as const;

type ProjectTab = (typeof projectTabs)[number]["id"];

function humanize(value: string) {
  return value
    .split("_")
    .map((part) => part.charAt(0) + part.slice(1).toLowerCase())
    .join(" ");
}

function formatUSD(value: number) {
  return new Intl.NumberFormat("en-US", {
    style: "currency",
    currency: "USD",
    maximumFractionDigits: 0,
  }).format(value);
}

function formatRelativeTime(value: string) {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return "Date unavailable";

  const elapsed = Date.now() - date.getTime();
  const days = Math.floor(elapsed / 86_400_000);
  if (days < 0) return date.toLocaleDateString();
  if (days === 0) return "Today";
  if (days < 7) return `${days}d ago`;
  return date.toLocaleDateString();
}

const PROJECTS_PAGE_SIZE = 20;

/**
 * search/category/type/status/page are now sent straight to the API (see
 * projectRouter.getAll), so this only adjusts the ordering/visibility of the
 * page that already came back — it never hides a match the server reported.
 */
function applyTabView(projects: Project[], tab: ProjectTab) {
  if (tab === "funded") {
    return projects.filter(
      (project) =>
        project.status === "FUNDED" || project.status === "COMPLETED",
    );
  }
  if (tab === "active") {
    return [...projects].sort(
      (a, b) =>
        new Date(b.updatedAt).getTime() - new Date(a.updatedAt).getTime(),
    );
  }
  if (tab === "newest") {
    return [...projects].sort(
      (a, b) =>
        new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime(),
    );
  }
  return projects;
}

export default function ProjectsPage() {
  const [activeTab, setActiveTab] = useState<ProjectTab>("all");
  const [searchQuery, setSearchQuery] = useState("");
  const [debouncedSearch, setDebouncedSearch] = useState("");
  const [selectedCategory, setSelectedCategory] = useState("all");
  const [selectedProjectType, setSelectedProjectType] = useState<
    ProjectType | "all"
  >("all");
  const [selectedStatus, setSelectedStatus] = useState<ProjectStatus | "all">(
    "all",
  );
  const [page, setPage] = useState(1);

  // Debounce free-text search so every keystroke doesn't fire a request.
  useEffect(() => {
    const timer = setTimeout(() => setDebouncedSearch(searchQuery), 300);
    return () => clearTimeout(timer);
  }, [searchQuery]);

  // A filter change invalidates whatever page we were on.
  useEffect(() => {
    setPage(1);
  }, [debouncedSearch, selectedCategory, selectedProjectType, selectedStatus]);

  const geo = useGeoFilter();
  // The map shows one wide page of pins; the list pages as before.
  const mapView = geo.view === "map";

  const categoryQuery = useEnumOptions("ProjectCategory");
  // Offer only types the API reports, so a filter never names a value an older API rejects.
  const projectTypeQuery = useEnumOptions("ProjectType");
  const projectTypeOptions = projectTypeQuery.options
    .map(({ id }) => id)
    .filter(isProjectType)
    .map((value) => ({ value, label: projectTypeLabel(value) }));
  const projectsQuery = api.project.getAll.useQuery({
    ...geo.input,
    limit: mapView ? 100 : PROJECTS_PAGE_SIZE,
    page: mapView ? 1 : page,
    search: debouncedSearch.trim() || undefined,
    category: selectedCategory !== "all" ? selectedCategory : undefined,
    projectType:
      selectedProjectType !== "all" ? selectedProjectType : undefined,
    status: selectedStatus !== "all" ? selectedStatus : undefined,
  });
  const projects = useMemo(
    () => projectsQuery.data?.items ?? [],
    [projectsQuery.data?.items],
  );
  const totalCount = projectsQuery.data?.totalCount ?? 0;
  const totalPages = projectsQuery.data?.totalPages ?? 0;

  // If a filter change (or a project disappearing) leaves `page` past the
  // end, clamp it back rather than stranding the view on an empty page.
  useEffect(() => {
    if (totalPages > 0 && page > totalPages) {
      setPage(totalPages);
    }
  }, [totalPages, page]);

  const categories = useMemo(
    () =>
      Array.from(
        new Set([
          ...categoryQuery.options.map(({ id }) => id),
          ...projects.flatMap(({ categories: values }) => values),
        ]),
      ).sort(),
    [categoryQuery.options, projects],
  );

  const social = useListSocial(
    "PROJECT",
    projects.map((project) => project.id),
  );
  const viewProjects = useMemo(
    () => applyTabView(projects, activeTab),
    [projects, activeTab],
  );
  const hasFilters =
    searchQuery.trim().length > 0 ||
    selectedCategory !== "all" ||
    selectedProjectType !== "all" ||
    selectedStatus !== "all";
  const [filtersOpen, setFiltersOpen] = useState(false);
  const clearFilters = () => {
    setSearchQuery("");
    setSelectedCategory("all");
    setSelectedProjectType("all");
    setSelectedStatus("all");
  };
  const activeFilterCount = [
    selectedCategory,
    selectedProjectType,
    selectedStatus,
  ].filter((value) => value !== "all").length;
  const canGoPrevious = page > 1;
  const canGoNext = totalPages > 0 && page < totalPages;

  const recentlyUpdatedInView = [...projects]
    .sort(
      (a, b) =>
        new Date(b.updatedAt).getTime() - new Date(a.updatedAt).getTime(),
    )
    .slice(0, 3);

  return (
    <FeedLayout
      sidebar={
        <Card className="border-border">
          <CardHeader className="border-border border-b pb-4">
            <CardTitle className="flex items-center gap-2 text-base">
              <RefreshCw className="text-primary size-4" />
              Recently updated
            </CardTitle>
          </CardHeader>
          <CardContent className="divide-border divide-y p-0">
            {recentlyUpdatedInView.length === 0 ? (
              <p className="text-muted-foreground p-4 text-sm">
                {projectsQuery.isLoading
                  ? "Loading…"
                  : projectsQuery.isError
                    ? "Unavailable right now."
                    : "None."}
              </p>
            ) : (
              recentlyUpdatedInView.map((project) => (
                <Link
                  key={project.id}
                  href={`/projects/${project.slug || project.id}`}
                  className="hover:bg-secondary flex min-h-14 items-center justify-between gap-3 p-4"
                >
                  <span className="line-clamp-2 text-sm font-semibold">
                    {project.title}
                  </span>
                  <span className="text-muted-foreground shrink-0 font-mono text-xs">
                    {formatRelativeTime(project.updatedAt)}
                  </span>
                </Link>
              ))
            )}
          </CardContent>
        </Card>
      }
    >
      <PageFrame variant="canvas" className="space-y-0">
        <div className="px-4 pt-4 sm:px-6 sm:pt-6">
          <PageHeader
            title="Projects"
            actions={
              <Button asChild>
                <Link href="/projects/create">
                  <Plus className="size-4" />
                  Define a project
                </Link>
              </Button>
            }
          />
        </div>

        <div className="px-4 pt-4 sm:px-6">
          <FeedFilterToolbar
            idPrefix="projects"
            searchLabel="Search all projects"
            searchInputType="search"
            query={searchQuery}
            onQueryChange={setSearchQuery}
            expanded={filtersOpen}
            onExpandedChange={setFiltersOpen}
            activeFilterCount={activeFilterCount}
            isFiltered={hasFilters}
            onClearAll={clearFilters}
            chips={
              <>
                {selectedCategory !== "all" && (
                  <FilterChip
                    label={categoryLabel(selectedCategory)}
                    onClear={() => setSelectedCategory("all")}
                  />
                )}
                {selectedProjectType !== "all" && (
                  <FilterChip
                    label={projectTypeLabel(selectedProjectType)}
                    onClear={() => setSelectedProjectType("all")}
                  />
                )}
                {selectedStatus !== "all" && (
                  <FilterChip
                    label={humanize(selectedStatus)}
                    onClear={() => setSelectedStatus("all")}
                  />
                )}
              </>
            }
          >
            <FeedFilterSelect
              id="projects-category-filter"
              label="Category"
              value={selectedCategory}
              onChange={setSelectedCategory}
              options={[
                { id: "all", label: "All categories" },
                ...categories.map((value) => ({
                  id: value,
                  label: categoryLabel(value),
                })),
              ]}
            />
            <FeedFilterSelect
              id="projects-type-filter"
              label="Type"
              value={selectedProjectType}
              onChange={(value) => {
                if (value === "all" || isProjectType(value)) {
                  setSelectedProjectType(value);
                }
              }}
              options={[
                { id: "all", label: "All types" },
                ...projectTypeOptions.map((option) => ({
                  id: option.value,
                  label: option.label,
                })),
              ]}
            />
            <FeedFilterSelect
              id="projects-status-filter"
              label="Status"
              value={selectedStatus}
              onChange={(value) => {
                if (value === "all" || isProjectStatus(value)) {
                  setSelectedStatus(value);
                }
              }}
              options={[
                { id: "all", label: "All statuses" },
                ...PROJECT_STATUSES.map((value) => ({
                  id: value,
                  label: humanize(value),
                })),
              ]}
            />
          </FeedFilterToolbar>
          {hasFilters && (
            <p className="text-muted-foreground pt-2 text-xs">
              Filters search every project, not just this page.
            </p>
          )}
        </div>

        <GeoFilterBar
          filter={geo.filter}
          onFilterChange={(next) => {
            setPage(1);
            geo.setFilter(next);
          }}
          view={geo.view}
          onViewChange={geo.setView}
        />

        <div
          className="border-border mt-4 grid grid-cols-4 border-b"
          role="tablist"
          aria-label="Project ordering"
          onKeyDown={handleTabListKeyDown}
        >
          {projectTabs.map((tab) => {
            const selected = activeTab === tab.id;
            return (
              <button
                key={tab.id}
                type="button"
                role="tab"
                id={`projects-tab-${tab.id}`}
                aria-selected={selected}
                aria-controls={`projects-panel-${tab.id}`}
                tabIndex={selected ? 0 : -1}
                onClick={() => setActiveTab(tab.id)}
                className={cn(
                  "border-border focus-visible:outline-ring flex min-h-12 items-center justify-center border-r px-1 text-center text-xs leading-tight font-semibold last:border-r-0 focus-visible:outline-2 focus-visible:-outline-offset-2 sm:text-sm",
                  selected
                    ? "bg-foreground text-background"
                    : "text-muted-foreground hover:bg-secondary hover:text-foreground",
                )}
              >
                {tab.label}
              </button>
            );
          })}
        </div>

        <div
          role="tabpanel"
          id={`projects-panel-${activeTab}`}
          aria-labelledby={`projects-tab-${activeTab}`}
          aria-live="polite"
        >
          {mapView ? (
            <DiscoveryMap
              pins={pinsFromItems(projects, (project) => ({
                id: project.id,
                title: project.title,
                href: `/projects/${project.slug}`,
                place: project.place,
              }))}
            />
          ) : (
            <QueryRegion
              query={projectsQuery}
              label="projects"
              isEmpty={(data) => data.items.length === 0}
              empty={{
                title: hasFilters ? "No matches" : "No projects yet",
                action: hasFilters ? (
                  <Button
                    type="button"
                    variant="outline"
                    onClick={clearFilters}
                  >
                    Clear filters
                  </Button>
                ) : (
                  <Button variant="outline" asChild>
                    <Link href="/projects/create">Define a project</Link>
                  </Button>
                ),
              }}
            >
              {() => (
                <div>
                  {viewProjects.length === 0 ? (
                    <p className="text-muted-foreground p-6 text-sm">
                      {activeTab === "funded"
                        ? "Nothing on this page is funded or complete."
                        : "Nothing on this page."}
                    </p>
                  ) : (
                    <div>
                      {viewProjects.map((project) => (
                        <ProjectRecord
                          key={project.id}
                          project={project}
                          cardProps={social.cardProps}
                        />
                      ))}
                    </div>
                  )}
                  <div className="border-border flex flex-wrap items-center justify-between gap-3 border-t p-4 text-xs">
                    <span className="text-muted-foreground">
                      {viewProjects.length === projects.length
                        ? `${projects.length} on this page`
                        : `${viewProjects.length} of ${projects.length} on this page`}
                      {totalCount > 0 ? ` · ${totalCount} total` : ""}
                    </span>
                    <div className="flex items-center gap-2">
                      <Button
                        type="button"
                        variant="outline"
                        size="sm"
                        onClick={() =>
                          setPage((current) => Math.max(1, current - 1))
                        }
                        disabled={!canGoPrevious}
                      >
                        <ChevronLeft className="size-4" />
                        Prev
                      </Button>
                      <span className="font-mono">
                        Page {page}
                        {totalPages > 0 ? ` of ${totalPages}` : ""}
                      </span>
                      <Button
                        type="button"
                        variant="outline"
                        size="sm"
                        onClick={() => setPage((current) => current + 1)}
                        disabled={!canGoNext}
                      >
                        Next
                        <ChevronRight className="size-4" />
                      </Button>
                    </div>
                  </div>
                </div>
              )}
            </QueryRegion>
          )}
        </div>
      </PageFrame>
    </FeedLayout>
  );
}

function ProjectRecord({
  project,
  cardProps,
}: {
  project: Project;
  cardProps: ReturnType<typeof useListSocial>["cardProps"];
}) {
  const routeId = project.slug || project.id;
  const fundingProgress =
    project.fundingGoal && project.fundingGoal > 0
      ? Math.min((project.currentFunding / project.fundingGoal) * 100, 100)
      : null;
  const tags =
    project.tags
      ?.split(",")
      .map((tag) => tag.trim())
      .filter(Boolean)
      .slice(0, 3) ?? [];

  return (
    <FeedCard
      {...cardProps(
        projectCard({
          ...project,
          slug: routeId,
          fundingPercent: fundingProgress,
          tags,
          creator: {
            id: project.createdById,
            name: project.createdBy?.name ?? "Unknown creator",
            image: project.createdBy?.image,
          },
        }),
      )}
      className="-mt-px first:mt-0"
      listing={{
        extra: (
          <>
            <div className="mt-3 flex flex-wrap items-center gap-2">
              <Badge variant="secondary">
                {projectTypeLabel(project.projectType)}
              </Badge>
              {project.featured && <Badge variant="warning">Featured</Badge>}
              {project.categories.map((category) => (
                <Badge key={category} variant="secondary">
                  {categoryLabel(category)}
                </Badge>
              ))}
            </div>
            <div className="border-primary mt-3 border-l-4 pl-3">
              <p className="text-muted-foreground font-mono text-xs font-bold tracking-widest uppercase">
                Solution
              </p>
              <p className="mt-1 line-clamp-3 text-sm leading-relaxed">
                {project.solution}
              </p>
            </div>
            {fundingProgress === null && project.currentFunding > 0 && (
              <p className="text-muted-foreground mt-3 font-mono text-xs">
                {formatUSD(project.currentFunding)} raised
              </p>
            )}
            <div className="text-muted-foreground mt-3 flex flex-wrap items-center gap-x-4 gap-y-2 text-sm">
              <span className="flex items-center gap-1.5">
                <Users className="size-4 shrink-0" aria-hidden="true" />
                {project.supportersCount.toLocaleString()} supporters
              </span>
              <span className="flex items-center gap-1.5">
                <Vote className="size-4 shrink-0" aria-hidden="true" />
                {project.votesCount.toLocaleString()} votes
              </span>
            </div>
          </>
        ),
      }}
    />
  );
}
