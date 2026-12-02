"use client";

import Link from "next/link";
import {
  ArrowLeft,
  Briefcase,
  Calendar,
  DollarSign,
  Edit,
  MapPin,
  Shield,
  Users,
} from "lucide-react";

import { ShareToFeedButton } from "~/components/feed/post-to-feed";
import { Button } from "~/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "~/components/ui/card";
import { MembersWithSkills } from "~/components/opportunities/members-with-skills";
import { Badge } from "~/components/ui/badge";
import { OpportunityBidsPanel } from "~/components/opportunities/opportunity-bids-panel";
import { BidForm } from "~/components/opportunities/bid-form";
import { formatEnumLabel } from "~/hooks/use-enum";
import { formatDateOnly } from "~/lib/utils";
import { PlaceSummary } from "~/components/geo/place-map";
import type { PlaceDto, WorkMode } from "~/lib/geo/types";

interface OpportunityData {
  id: string;
  title: string;
  slug: string;
  description: string;
  type: string;
  status: string;
  experienceLevel: string;
  requirements?: string;
  skills?: string;
  requiredSkills?: { slug: string; label: string }[];
  benefits?: string;
  location?: string;
  isRemote: boolean;
  workMode?: WorkMode;
  place?: PlaceDto | null;
  compensation?: number;
  compensationDetails?: string;
  deadline?: string;
  maxApplications?: number;
  applicationsCount: number;
  coverImage?: string;
  createdAt: string;
  updatedAt: string;
  closedAt?: string;
  posterId: string;
  guildId?: string;
  projectId?: string;
  taskId?: string;
  projectRole?: string;
  poster?: { id: string; name?: string; image?: string };
}

interface OpportunityDetailViewProps {
  opportunity: OpportunityData;
  isOwner: boolean;
}

const statusColors: Record<string, string> = {
  OPEN: "bg-neon-green/20 text-neon-green border-neon-green/30",
  CLOSED: "bg-muted text-muted-foreground border-border",
  FILLED: "bg-neon-pink/20 text-neon-pink border-neon-pink/30",
  DRAFT: "bg-yellow-500/20 text-yellow-500 border-yellow-500/30",
};

const roleLabels: Record<string, string> = {
  FOUNDER: "Founder",
  LEADER: "Leader",
  CORE_CONTRIBUTOR: "Core Contributor",
  CONTRIBUTOR: "Contributor",
  OBSERVER: "Observer",
};

export function OpportunityDetailView({
  opportunity,
  isOwner,
}: OpportunityDetailViewProps) {
  const skills = opportunity.skills
    ? opportunity.skills
        .split(",")
        .map((s) => s.trim())
        .filter(Boolean)
    : [];

  return (
    <div className="bg-background min-h-screen">
      <div className="mx-auto max-w-3xl px-4 py-8">
        {/* Header */}
        <div className="mb-8">
          <Button variant="ghost" asChild className="mb-4 -ml-2">
            <Link href="/opportunities">
              <ArrowLeft className="mr-2 h-4 w-4" />
              Back to opportunities
            </Link>
          </Button>

          <div className="flex items-start justify-between gap-4">
            <div>
              <div className="mb-2 flex items-center gap-3">
                <div className="bg-neon-pink/20 flex h-10 w-10 items-center justify-center rounded-lg">
                  <Briefcase className="text-neon-pink h-5 w-5" />
                </div>
                <Badge
                  variant="outline"
                  className={statusColors[opportunity.status] ?? ""}
                >
                  {formatEnumLabel(opportunity.status)}
                </Badge>
              </div>
              <h1 className="text-3xl font-bold">{opportunity.title}</h1>
              {opportunity.poster?.name && (
                <p className="text-muted-foreground mt-1">
                  Posted by {opportunity.poster.name}
                </p>
              )}
            </div>

            {isOwner && (
              <div className="flex flex-wrap items-start gap-2">
                <Button asChild variant="outline">
                  <Link href={`/opportunities/${opportunity.slug}/edit`}>
                    <Edit className="mr-2 h-4 w-4" />
                    Edit
                  </Link>
                </Button>
                <ShareToFeedButton
                  subjectKind="OPPORTUNITY"
                  subjectId={opportunity.id}
                />
              </div>
            )}
          </div>
        </div>

        <div className="space-y-6">
          {/* Quick Info Bar */}
          <div className="text-muted-foreground flex flex-wrap gap-4 text-sm">
            <span className="flex items-center gap-1.5">
              <Briefcase className="h-4 w-4" />
              {formatEnumLabel(opportunity.type)}
            </span>
            <span className="flex items-center gap-1.5">
              <Shield className="h-4 w-4" />
              {formatEnumLabel(opportunity.experienceLevel)}
            </span>
            {opportunity.location && (
              <span className="flex items-center gap-1.5">
                <MapPin className="h-4 w-4" />
                {opportunity.location}
              </span>
            )}
            {opportunity.isRemote && (
              <Badge variant="secondary" className="text-xs">
                Remote
              </Badge>
            )}
            {opportunity.projectRole && (
              <span className="flex items-center gap-1.5">
                <Users className="h-4 w-4" />
                {roleLabels[opportunity.projectRole] ?? opportunity.projectRole}
              </span>
            )}
          </div>

          <PlaceSummary
            place={opportunity.place}
            workMode={opportunity.workMode}
            title={opportunity.title}
          />

          {/* Description */}
          <Card className="bg-card border-border">
            <CardHeader className="pb-3">
              <CardTitle className="text-lg">Description</CardTitle>
            </CardHeader>
            <CardContent>
              <p className="text-sm leading-relaxed whitespace-pre-wrap">
                {opportunity.description}
              </p>
            </CardContent>
          </Card>

          {/* Skills */}
          {skills.length > 0 && (
            <Card className="bg-card border-border">
              <CardHeader className="pb-3">
                <CardTitle className="text-lg">Required Skills</CardTitle>
              </CardHeader>
              <CardContent>
                <div className="flex flex-wrap gap-2">
                  {skills.map((skill) => (
                    <Badge key={skill} variant="secondary">
                      {skill}
                    </Badge>
                  ))}
                </div>
              </CardContent>
            </Card>
          )}

          <MembersWithSkills skills={opportunity.requiredSkills ?? []} />

          {/* Compensation */}
          {(opportunity.compensationDetails || opportunity.compensation) && (
            <Card className="bg-card border-border">
              <CardHeader className="pb-3">
                <CardTitle className="flex items-center gap-2 text-lg">
                  <DollarSign className="text-neon-green h-5 w-5" />
                  Compensation
                </CardTitle>
              </CardHeader>
              <CardContent>
                <div className="grid grid-cols-2 gap-4">
                  {opportunity.compensationDetails && (
                    <div>
                      <p className="text-muted-foreground mb-1 text-sm">
                        Model
                      </p>
                      <p className="font-medium">
                        {formatEnumLabel(opportunity.compensationDetails)}
                      </p>
                    </div>
                  )}
                  {opportunity.compensation != null && (
                    <div>
                      <p className="text-muted-foreground mb-1 text-sm">
                        Amount
                      </p>
                      <p className="font-medium">{opportunity.compensation}</p>
                    </div>
                  )}
                </div>
              </CardContent>
            </Card>
          )}

          {/* Deadline & Stats */}
          <Card className="bg-card border-border">
            <CardHeader className="pb-3">
              <CardTitle className="flex items-center gap-2 text-lg">
                <Calendar className="h-5 w-5" />
                Details
              </CardTitle>
            </CardHeader>
            <CardContent>
              <div className="grid grid-cols-2 gap-4 text-sm">
                {opportunity.deadline && (
                  <div>
                    <p className="text-muted-foreground mb-1">Deadline</p>
                    <p className="font-medium">
                      {formatDateOnly(opportunity.deadline)}
                    </p>
                  </div>
                )}
                <div>
                  <p className="text-muted-foreground mb-1">Applications</p>
                  <p className="font-medium">
                    {opportunity.applicationsCount}
                    {opportunity.maxApplications
                      ? ` / ${opportunity.maxApplications}`
                      : ""}
                  </p>
                </div>
                <div>
                  <p className="text-muted-foreground mb-1">Posted</p>
                  <p className="font-medium">
                    {new Date(opportunity.createdAt).toLocaleDateString()}
                  </p>
                </div>
                {opportunity.closedAt && (
                  <div>
                    <p className="text-muted-foreground mb-1">Closed</p>
                    <p className="font-medium">
                      {new Date(opportunity.closedAt).toLocaleDateString()}
                    </p>
                  </div>
                )}
              </div>
            </CardContent>
          </Card>

          {isOwner ? (
            <OpportunityBidsPanel opportunityId={opportunity.id} />
          ) : (
            <BidForm
              opportunityId={opportunity.id}
              opportunityStatus={opportunity.status}
              projectId={opportunity.projectId}
            />
          )}
        </div>
      </div>
    </div>
  );
}
