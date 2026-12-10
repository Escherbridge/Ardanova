"use client";

import { useState } from "react";
import { useSession } from "next-auth/react";
import {
  AlertTriangle,
  Gavel,
  ChevronDown,
  ChevronUp,
  Loader2,
  Info,
} from "lucide-react";
import { api } from "~/trpc/react";
import { describeQueryError } from "~/components/ui/query-error-copy";
import { Card, CardContent, CardHeader } from "~/components/ui/card";
import { Button } from "~/components/ui/button";
import { Badge } from "~/components/ui/badge";
import { EscrowStatusBadge } from "~/components/escrow/escrow-status-badge";
import { DisputeDetail } from "~/components/escrow/dispute-detail";
import { EscrowTimeline } from "~/components/escrow/escrow-timeline";
import { cn } from "~/lib/utils";
import type { TaskEscrowDto } from "~/lib/contracts/task-escrow-contract";

function DisputeCard({
  escrow,
  expanded,
  onToggle,
  onResolved,
}: {
  escrow: TaskEscrowDto;
  expanded: boolean;
  onToggle: () => void;
  onResolved: () => void;
}) {
  return (
    <Card
      className={cn(
        "border-2 transition-colors",
        expanded
          ? "border-neon-pink/40"
          : "border-border hover:border-foreground/30",
      )}
    >
      {/* Summary row */}
      <CardHeader className="pb-3">
        <div className="flex items-start gap-4">
          {/* Alert icon */}
          <div className="border-neon-pink/30 bg-neon-pink/10 mt-0.5 flex h-9 w-9 shrink-0 items-center justify-center rounded-none border-2">
            <AlertTriangle className="text-neon-pink h-4 w-4" />
          </div>

          {/* Info */}
          <div className="min-w-0 flex-1 space-y-1">
            <div className="flex flex-wrap items-center gap-2">
              <p className="font-mono text-sm font-medium">
                Task{" "}
                <span className="text-muted-foreground">
                  {escrow.taskId.slice(0, 12)}...
                </span>
              </p>
              <EscrowStatusBadge status={escrow.status} size="sm" />
            </div>
            <div className="text-muted-foreground flex flex-wrap gap-x-4 gap-y-1 text-xs">
              <span>
                Funder:{" "}
                <span className="font-mono">
                  {escrow.funderId.slice(0, 12)}...
                </span>
              </span>
              <span>
                Amount:{" "}
                <span className="text-neon-pink font-mono font-bold">
                  {escrow.amount.toLocaleString("en-US", {
                    minimumFractionDigits: 2,
                    maximumFractionDigits: 6,
                  })}
                </span>
              </span>
            </div>
          </div>

          {/* Toggle */}
          <Button
            variant="ghost"
            size="sm"
            onClick={onToggle}
            className="shrink-0 gap-1 text-xs"
          >
            {expanded ? (
              <>
                Collapse <ChevronUp className="h-3.5 w-3.5" />
              </>
            ) : (
              <>
                View Details <ChevronDown className="h-3.5 w-3.5" />
              </>
            )}
          </Button>
        </div>
      </CardHeader>

      {/* Expanded panel */}
      {expanded && (
        <CardContent className="border-border space-y-6 border-t pt-6">
          <div className="grid gap-6 lg:grid-cols-2">
            <DisputeDetail escrow={escrow} onResolved={onResolved} />
            <EscrowTimeline
              escrow={{
                createdAt: escrow.createdAt,
                releasedAt: escrow.releasedAt,
                refundedAt: escrow.refundedAt,
                disputedAt: escrow.disputedAt,
                status: escrow.status,
              }}
            />
          </div>
        </CardContent>
      )}
    </Card>
  );
}

export default function AdminDisputesPage() {
  const { data: session } = useSession();
  const [expandedId, setExpandedId] = useState<string | null>(null);

  const isAdmin = session?.user?.role === "ADMIN";
  const utils = api.useUtils();
  const {
    data: disputedEscrows,
    isLoading,
    error,
  } = api.taskEscrow.listDisputed.useQuery(undefined, {
    enabled: isAdmin,
  });

  const handleResolved = () => {
    void utils.taskEscrow.listDisputed.invalidate();
  };

  const toggleExpand = (id: string) => {
    setExpandedId((prev) => (prev === id ? null : id));
  };

  if (!session?.user) {
    return (
      <div className="flex min-h-[60vh] items-center justify-center">
        <Loader2 className="text-neon-green h-8 w-8 animate-spin" />
      </div>
    );
  }

  if (session.user.role !== "ADMIN") {
    return (
      <div className="flex min-h-[60vh] items-center justify-center">
        <p className="text-muted-foreground">
          You do not have permission to view this page.
        </p>
      </div>
    );
  }

  return (
    <div className="container mx-auto max-w-5xl space-y-8 px-4 py-8">
      {/* Header */}
      <div className="border-border space-y-2 border-b pb-6">
        <div className="flex items-center gap-3">
          <Gavel className="text-neon-pink h-8 w-8" />
          <div>
            <h1 className="text-3xl font-bold tracking-tight">
              Dispute Review
            </h1>
            <p className="text-muted-foreground text-sm">
              Every dispute raised over money set aside for work, across every
              funder.
            </p>
          </div>
          {!isLoading && (
            <Badge variant="neon-pink" size="lg" className="ml-auto shrink-0">
              {(disputedEscrows ?? []).length} open
            </Badge>
          )}
        </div>
      </div>

      {/*
        The honest scope of this workspace. It is restored, not decorative: the endpoints the
        earlier banner asked for now exist (admin-credentialed listDisputed + resolve), but the
        backend still adjudicates exactly two outcomes and records no reviewer against the
        escrow. See TaskEscrowService.ResolveAsync: REFUND and REJECT are the whole vocabulary,
        and TaskEscrow carries disputedByUserId with no matching resolvedBy column. Say so here
        until it supports more.
      */}
      <div className="border-system/30 bg-system/5 flex items-start gap-3 rounded-md border p-4 text-sm">
        <Info className="text-system mt-0.5 h-4 w-4 shrink-0" />
        <div className="text-system space-y-2">
          <p>
            <span className="font-semibold">What this page can decide:</span>{" "}
            two outcomes, and only these two. You can return the money to the
            person who set it aside, or dismiss the dispute — which puts the
            money back to &ldquo;set aside&rdquo; and leaves releasing it with
            them.
          </p>
          <p>
            <span className="font-semibold">What it cannot do yet:</span> it
            cannot split an amount between the two sides, and it cannot pay the
            worker over the funder&apos;s objection. Your decision is recorded
            as the money&apos;s next state only — no reviewer and no reasoning
            is stored against this dispute, so keep your own record of why.
          </p>
        </div>
      </div>

      {/* Loading */}
      {isLoading && (
        <div className="flex items-center justify-center py-20">
          <Loader2 className="text-neon-pink h-8 w-8 animate-spin" />
        </div>
      )}

      {/* Error */}
      {error && !isLoading && (
        <Card className="border-destructive/30 border-2">
          <CardContent className="flex flex-col items-center justify-center py-12">
            <AlertTriangle className="text-destructive mb-3 h-10 w-10" />
            <p className="text-destructive font-medium">
              Failed to load disputes
            </p>
            <p className="text-muted-foreground mt-1 text-sm">
              {describeQueryError(error).explanation}
            </p>
          </CardContent>
        </Card>
      )}

      {/* Empty state */}
      {!isLoading && !error && (disputedEscrows ?? []).length === 0 && (
        <Card className="border-border border-2">
          <CardContent className="flex flex-col items-center justify-center py-20">
            <Gavel className="text-muted-foreground/30 mb-4 h-16 w-16" />
            <p className="text-muted-foreground text-lg font-medium">
              No open disputes
            </p>
            <p className="text-muted-foreground mt-1 text-sm">
              All escrows are in good standing.
            </p>
          </CardContent>
        </Card>
      )}

      {/* Dispute list */}
      {!isLoading && !error && (disputedEscrows ?? []).length > 0 && (
        <div className="space-y-4">
          {(disputedEscrows ?? []).map((escrow) => (
            <DisputeCard
              key={escrow.id}
              escrow={escrow}
              expanded={expandedId === escrow.id}
              onToggle={() => toggleExpand(escrow.id)}
              onResolved={handleResolved}
            />
          ))}
        </div>
      )}
    </div>
  );
}
