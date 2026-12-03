"use client";

import { describeMutationError } from "~/components/ui/query-error-copy";

import { useState, type ReactNode } from "react";
import Link from "next/link";
import { useParams, useSearchParams } from "next/navigation";
import { useSession } from "next-auth/react";
import { toast } from "sonner";
import {
  ArrowLeft,
  Eye,
  Loader2,
  Pencil,
  Rocket,
  ShieldCheck,
} from "lucide-react";

import { ShareToFeedButton } from "~/components/feed/post-to-feed";
import { feedRoutes } from "~/lib/feed/routes";
import { api } from "~/trpc/react";
import { Avatar, AvatarFallback, AvatarImage } from "~/components/ui/avatar";
import { Badge } from "~/components/ui/badge";
import { Button } from "~/components/ui/button";
import { Progress } from "~/components/ui/progress";
import { HashtagList } from "~/components/hashtags";
import {
  CommentsTab,
  DEFAULT_PROJECT_TAB,
  EquityTab,
  FundingTab,
  OpportunitiesTab,
  OverviewTab,
  PROJECT_TABS,
  ProjectFeedTab,
  ProjectFollowButton,
  ProposalsTab,
  RoadmapTab,
  SprintsTab,
  TasksTab,
  TeamTab,
  projectLedeOf,
  projectTabFrom,
  projectTagsOf,
  useProjectFollow,
  type ProjectTab,
} from "~/components/projects";
import type {
  ProjectDuration,
  ProjectStatus,
} from "~/lib/contracts/project-contract";
import { handleTabListKeyDown } from "~/lib/accessibility";
import { cn } from "~/lib/utils";

/** Writes the open tab into `?tab=` without a navigation; Next syncs it into `useSearchParams`. */
function replaceTabInUrl(tab: ProjectTab) {
  const url = new URL(window.location.href);
  url.searchParams.set("tab", tab);
  window.history.replaceState(null, "", url);
}

const statusVariants: Record<
  ProjectStatus,
  | "neon"
  | "neon-green"
  | "neon-purple"
  | "warning"
  | "secondary"
  | "destructive"
> = {
  DRAFT: "secondary",
  PUBLISHED: "neon",
  SEEKING_SUPPORT: "warning",
  FUNDED: "neon-green",
  IN_PROGRESS: "neon-purple",
  COMPLETED: "neon-green",
  CANCELLED: "destructive",
};

const durationLabels: Record<ProjectDuration, string> = {
  ONE_TWO_WEEKS: "1-2 weeks",
  ONE_THREE_MONTHS: "1-3 months",
  THREE_SIX_MONTHS: "3-6 months",
  SIX_TWELVE_MONTHS: "6-12 months",
  ONE_TWO_YEARS: "1-2 years",
  TWO_PLUS_YEARS: "2+ years",
  ONGOING: "Ongoing",
};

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

export default function ProjectDetailPage() {
  const params = useParams();
  const searchParams = useSearchParams();
  const routeId = params.slug as string;
  const proposalId = searchParams.get("proposalId");
  // A tab the reader picked holds only for the URL it was picked on, so a link to ?tab=comments still lands.
  const search = searchParams.toString();
  const [pickedTab, setPickedTab] = useState<{
    tab: ProjectTab;
    onSearch: string;
  } | null>(null);
  const activeTab =
    pickedTab?.onSearch === search
      ? pickedTab.tab
      : (projectTabFrom(searchParams) ?? DEFAULT_PROJECT_TAB);
  const selectTab = (tab: ProjectTab) => {
    setPickedTab({ tab, onSearch: search });
    replaceTabInUrl(tab);
  };
  const { data: session } = useSession();
  const utils = api.useUtils();

  const projectQuery = api.project.getById.useQuery({ id: routeId });
  const project = projectQuery.data;
  const publishMutation = api.project.publish.useMutation({
    onSuccess: () => {
      toast.success("Project published — it's now visible to the community");
      void utils.project.getById.invalidate({ id: routeId });
    },
    onError: (error) => {
      toast.error(describeMutationError(error, "publish the project"));
    },
  });
  const membersQuery = api.project.getMembers.useQuery(
    { projectId: project?.id ?? "" },
    { enabled: Boolean(project?.id) },
  );
  // The header's funding stat must agree with the Funding tab: both follow `isFundable`.
  const fundingStateQuery = api.projectTokens.getFunding.useQuery(
    { projectId: project?.id ?? "" },
    { enabled: Boolean(project?.id) },
  );
  const credentialsQuery =
    api.membershipCredential.getActiveByProjectId.useQuery(
      { projectId: project?.id ?? "" },
      { enabled: Boolean(project?.id) },
    );

  const currentUserId = session?.user?.id;
  const isOwner = Boolean(
    currentUserId && project?.createdById === currentUserId,
  );
  const userMember = membersQuery.data?.find(
    (member) => member.userId === currentUserId,
  );
  const isMember = isOwner || Boolean(userMember);
  // Follow is for readers known to be off the team; until the member list answers, neither Follow nor its read.
  const membershipKnown = isOwner || membersQuery.data !== undefined;
  const follow = useProjectFollow(
    project?.id ?? "",
    Boolean(project && currentUserId && membershipKnown && !isMember),
  );
  const canManageProject =
    isOwner ||
    userMember?.role === "FOUNDER" ||
    userMember?.role === "LEADER" ||
    userMember?.role === "CORE_CONTRIBUTOR";
  const canonicalRouteId = project?.slug || project?.id || routeId;
  const author = session?.user?.id
    ? {
        id: session.user.id,
        name: session.user.name ?? null,
        image: session.user.image ?? null,
      }
    : null;

  if (projectQuery.isLoading) {
    return (
      <div className="flex min-h-[60vh] items-center justify-center p-6">
        <div className="flex items-center gap-3" role="status">
          <Loader2 className="text-primary size-5 animate-spin" />
          <span className="text-sm">Loading project</span>
        </div>
      </div>
    );
  }

  if (projectQuery.error || !project) {
    return (
      <div className="mx-auto flex min-h-[60vh] max-w-xl flex-col items-start justify-center gap-5 p-6">
        <h1 className="text-2xl font-black">
          {projectQuery.error
            ? "This project didn't load."
            : "Project not found"}
        </h1>
        <div className="flex flex-wrap gap-2">
          {projectQuery.error && (
            <Button type="button" onClick={() => void projectQuery.refetch()}>
              Try again
            </Button>
          )}
          <Button asChild variant="outline">
            <Link href="/projects">
              <ArrowLeft className="size-4" />
              Back to projects
            </Link>
          </Button>
        </div>
      </div>
    );
  }

  const creatorName = project.createdBy?.name ?? "Unknown creator";
  const creatorInitial =
    project.createdBy?.name?.charAt(0).toUpperCase() ?? "?";
  const fundingGoal = project.fundingGoal;
  const fundingProgress =
    fundingGoal && fundingGoal > 0
      ? Math.min((project.currentFunding / fundingGoal) * 100, 100)
      : null;
  const lede = projectLedeOf(project);
  const projectTags = projectTagsOf(project);

  return (
    <div className="bg-background min-h-screen">
      <header className="border-border border-b">
        <div className="mx-auto max-w-6xl px-4 py-6 sm:px-6 sm:py-8">
          <Button variant="ghost" asChild className="mb-4 -ml-3">
            <Link href="/projects">
              <ArrowLeft className="size-4" />
              Back to projects
            </Link>
          </Button>

          <div className="flex flex-wrap items-center gap-2">
            <Badge variant={statusVariants[project.status]}>
              {humanize(project.status)}
            </Badge>
            {project.duration && (
              <Badge variant="secondary">
                {durationLabels[project.duration]}
              </Badge>
            )}
          </div>

          <h1 className="mt-3 max-w-3xl text-3xl font-black tracking-tight sm:text-4xl">
            {project.title}
          </h1>

          {lede && (
            <p className="text-muted-foreground mt-2 max-w-2xl text-base leading-relaxed">
              {lede}
            </p>
          )}

          {(projectTags.linked.length > 0 || projectTags.plain.length > 0) && (
            <div className="mt-3 flex flex-wrap items-center gap-1.5">
              <HashtagList tags={projectTags.linked} />
              {projectTags.plain.map((text) => (
                <span
                  key={text}
                  className="border-border text-muted-foreground inline-flex min-h-8 items-center border border-dashed px-2 text-xs"
                >
                  {text}
                </span>
              ))}
            </div>
          )}

          {/* Primary action first (Follow for readers, Publish for a draft), then Share, then management. */}
          <div className="mt-5 flex flex-wrap items-center gap-2">
            <ProjectFollowButton follow={follow} projectTitle={project.title} />
            {canManageProject && project.status === "DRAFT" && (
              <Button
                type="button"
                onClick={() => publishMutation.mutate({ id: project.id })}
                disabled={publishMutation.isPending}
              >
                {publishMutation.isPending ? (
                  <Loader2 className="size-4 animate-spin" />
                ) : (
                  <Rocket className="size-4" />
                )}
                Publish
              </Button>
            )}
            <ShareToFeedButton
              subjectKind="PROJECT"
              subjectId={project.id}
              canShare={
                Boolean(currentUserId) && (!membershipKnown || isMember)
              }
            />
            {canManageProject && (
              <Button asChild variant="outline">
                <Link href={`/projects/${canonicalRouteId}/edit`}>
                  <Pencil className="size-4" />
                  Edit
                </Link>
              </Button>
            )}
            {isOwner ? (
              <Button asChild variant="outline">
                <Link href={feedRoutes.newProduct(canonicalRouteId)}>
                  Add shop item
                </Link>
              </Button>
            ) : null}
          </div>

          <div className="border-border mt-6 flex flex-wrap items-center justify-between gap-x-8 gap-y-4 border-t pt-5">
            <Link
              href={`/dashboard/profile/${project.createdById}`}
              aria-label={`Created by ${creatorName}`}
              className="hover:text-primary inline-flex min-h-11 items-center gap-2.5 text-sm"
            >
              <Avatar className="border-border size-8 border">
                <AvatarImage src={project.createdBy?.image ?? undefined} />
                <AvatarFallback>{creatorInitial}</AvatarFallback>
              </Avatar>
              <span className="font-semibold">{creatorName}</span>
            </Link>

            <dl className="flex flex-wrap gap-x-8 gap-y-3">
              <Metric
                label="Supporters"
                value={project.supportersCount.toLocaleString()}
              />
              <Metric
                label="Votes"
                value={project.votesCount.toLocaleString()}
              />
              <Metric
                label="Views"
                value={project.viewsCount.toLocaleString()}
                icon={<Eye className="size-3.5" aria-hidden="true" />}
              />
              <Metric
                label="Funding"
                value={formatUSD(project.currentFunding)}
              />
              <Metric
                label="Credentials"
                value={
                  credentialsQuery.isLoading
                    ? "Loading"
                    : credentialsQuery.error
                      ? "Unavailable"
                      : String(credentialsQuery.data?.length ?? 0)
                }
                icon={<ShieldCheck className="size-3.5" aria-hidden="true" />}
              />
            </dl>
          </div>

          {fundingProgress !== null &&
            fundingGoal !== null &&
            fundingStateQuery.data?.isFundable === true && (
              <div className="mt-5 max-w-xl">
                <div className="mb-2 flex flex-wrap justify-between gap-2 text-sm">
                  <span className="font-semibold">Funding goal</span>
                  <span className="text-muted-foreground font-mono">
                    {formatUSD(project.currentFunding)} of{" "}
                    {formatUSD(fundingGoal)}
                  </span>
                </div>
                <Progress
                  value={fundingProgress}
                  variant="neon"
                  aria-label={`Funding progress for ${project.title}`}
                />
              </div>
            )}

          {project.commerceEnabled && (
            <p className="border-primary text-muted-foreground mt-5 max-w-2xl border-l-2 pl-3 text-sm">
              {project.storefrontDescription ??
                "This project has a storefront."}{" "}
              Units, credentials, and approved ownership shares are separate
              records with separate rights.
            </p>
          )}
        </div>
      </header>

      <div className="border-border bg-background border-b">
        <div
          className="mx-auto flex max-w-6xl overflow-x-auto px-4 sm:px-6"
          role="tablist"
          aria-label="Project workspace"
          onKeyDown={handleTabListKeyDown}
        >
          {PROJECT_TABS.map((tab) => {
            const selected = activeTab === tab.id;
            return (
              <button
                key={tab.id}
                type="button"
                role="tab"
                id={`project-workspace-tab-${tab.id}`}
                aria-selected={selected}
                aria-controls={`project-workspace-panel-${tab.id}`}
                tabIndex={selected ? 0 : -1}
                onClick={() => selectTab(tab.id)}
                className={cn(
                  "focus-visible:ring-ring -mb-px flex min-h-11 shrink-0 items-center border-b-2 px-3.5 text-sm font-semibold focus-visible:ring-2 focus-visible:outline-none focus-visible:ring-inset",
                  selected
                    ? "border-primary text-foreground"
                    : "text-muted-foreground hover:text-foreground border-transparent",
                )}
              >
                {tab.label}
              </button>
            );
          })}
        </div>
      </div>

      <section
        className="mx-auto max-w-6xl px-4 py-6 sm:px-6 sm:py-8"
        role="tabpanel"
        id={`project-workspace-panel-${activeTab}`}
        aria-labelledby={`project-workspace-tab-${activeTab}`}
      >
        {activeTab === "feed" && (
          <ProjectFeedTab
            projectId={project.id}
            projectStatus={project.status}
            author={author}
            canPost={isMember}
            follow={follow}
          />
        )}
        {activeTab === "overview" && <OverviewTab project={project} />}
        {activeTab === "team" && (
          <TeamTab
            projectId={project.id}
            projectSlug={canonicalRouteId}
            isOwner={isOwner}
          />
        )}
        {activeTab === "funding" && (
          <FundingTab projectId={project.id} projectSlug={canonicalRouteId} />
        )}
        {activeTab === "equity" && <EquityTab projectId={project.id} />}
        {activeTab === "proposals" && (
          <ProposalsTab
            projectId={project.id}
            isOwner={isOwner}
            isMember={isMember}
            selectedProposalId={proposalId ?? undefined}
            userId={currentUserId}
          />
        )}
        {activeTab === "opportunities" && (
          <OpportunitiesTab
            projectId={project.id}
            projectSlug={canonicalRouteId}
            isOwner={isOwner}
            canComment={Boolean(currentUserId)}
            userRole={userMember?.role}
          />
        )}
        {activeTab === "tasks" && (
          <TasksTab
            projectId={project.id}
            isOwner={isOwner}
            projectName={project.title}
            projectSlug={project.slug ?? undefined}
          />
        )}
        {activeTab === "roadmap" && (
          <RoadmapTab projectId={project.id} isOwner={isOwner} />
        )}
        {activeTab === "sprints" && (
          <SprintsTab projectId={project.id} canManage={canManageProject} />
        )}
        {activeTab === "comments" && <CommentsTab projectId={project.id} />}
      </section>
    </div>
  );
}

function Metric({
  label,
  value,
  icon,
}: {
  label: string;
  value: string;
  icon?: ReactNode;
}) {
  return (
    <div>
      <dt className="text-muted-foreground flex items-center gap-1.5 text-xs">
        {icon}
        {label}
      </dt>
      <dd className="mt-0.5 font-mono text-base font-bold">{value}</dd>
    </div>
  );
}
