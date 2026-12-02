"use client";

import Link from "next/link";
import { useSession } from "next-auth/react";

import { Avatar, AvatarFallback, AvatarImage } from "~/components/ui/avatar";
import { Card, CardContent, CardHeader, CardTitle } from "~/components/ui/card";
import { api } from "~/trpc/react";

const PANEL_LIMIT = 6;

/**
 * Signed-in readers see who already holds the skills a role asks for. Only the matcher's public
 * fields (name, photo, which skills matched) are shown; accounts under
 * Directory:HiddenAccountIdPrefixes (qa-) never come back from the API, as on /people.
 */
export function MembersWithSkills({
  skills,
}: {
  skills: readonly { slug: string; label: string }[];
}) {
  const { status } = useSession();
  const slugs = skills.map((skill) => skill.slug);
  const matches = api.skill.matchingMembers.useQuery(
    { slugs, limit: PANEL_LIMIT },
    { enabled: status === "authenticated" && slugs.length > 0 },
  );

  const members = matches.data ?? [];
  if (status !== "authenticated" || slugs.length === 0) return null;
  if (matches.isSuccess && members.length === 0) return null;

  return (
    <Card className="bg-card border-border">
      <CardHeader className="pb-3">
        <CardTitle className="text-lg">Members with these skills</CardTitle>
      </CardHeader>
      <CardContent>
        {matches.isLoading ? (
          <p role="status" className="text-muted-foreground text-sm">
            Finding members…
          </p>
        ) : matches.isError ? (
          <p role="alert" className="text-muted-foreground text-sm">
            Members could not be loaded right now.
          </p>
        ) : (
          <ul className="list-none space-y-3">
            {members.map((member) => (
              <li key={member.userId}>
                <Link
                  href={`/dashboard/profile/${member.userId}`}
                  className="focus-visible:ring-ring flex min-h-11 items-center gap-3 focus-visible:ring-2 focus-visible:outline-none"
                >
                  <Avatar className="size-9">
                    {member.image ? (
                      <AvatarImage src={member.image} alt="" />
                    ) : null}
                    <AvatarFallback className="text-xs">
                      {(member.name ?? "?").slice(0, 1).toUpperCase()}
                    </AvatarFallback>
                  </Avatar>
                  <span className="min-w-0">
                    <span className="block truncate text-sm font-medium">
                      {member.name ?? "Member"}
                    </span>
                    <span className="text-muted-foreground block truncate text-xs">
                      {member.matchedSkills.join(", ")}
                    </span>
                  </span>
                </Link>
              </li>
            ))}
          </ul>
        )}
      </CardContent>
    </Card>
  );
}
