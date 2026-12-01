"use client";

import { useEffect } from "react";
import { useParams, useRouter } from "next/navigation";
import Link from "next/link";
import { ArrowLeft, Loader2 } from "lucide-react";

import { Button } from "~/components/ui/button";
import { api } from "~/trpc/react";

export default function ProposalDetailPage() {
  const params = useParams();
  const router = useRouter();
  const id = params.id as string;

  const { data: proposal, isLoading } =
    api.governance.getByIdWithProjectSlug.useQuery({ id });

  useEffect(() => {
    if (proposal?.projectSlug) {
      router.push(
        `/projects/${proposal.projectSlug}?tab=proposals&proposalId=${id}`,
      );
    }
  }, [proposal, router, id]);

  if (isLoading) {
    return (
      <div className="bg-background flex min-h-screen items-center justify-center">
        <Loader2 className="text-primary size-8 animate-spin" />
        <p className="text-muted-foreground ml-3">Opening the project…</p>
      </div>
    );
  }

  if (!proposal) {
    return (
      <div className="bg-background flex min-h-screen flex-col items-center justify-center">
        <h1 className="text-foreground text-2xl font-bold">
          Proposal not found
        </h1>
        <Button asChild className="mt-4">
          <Link href="/governance">
            <ArrowLeft className="mr-2 size-4" />
            Back to governance
          </Link>
        </Button>
      </div>
    );
  }

  return null;
}
