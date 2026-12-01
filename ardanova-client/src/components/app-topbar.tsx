"use client";

import { Radio } from "lucide-react";
import Link from "next/link";
import { usePathname } from "next/navigation";

import { type WorkspaceUser } from "~/components/app-sidebar";
import { NovaAssistant } from "~/components/ai/nova-assistant";
import { NotificationBell } from "~/components/notifications";
import { ArdaNovaWordmark } from "~/components/brand/wordmark";

export function AppTopbar({
  user,
  authPreview = false,
}: {
  user?: WorkspaceUser | null;
  authPreview?: boolean;
}) {
  const pathname = usePathname();

  return (
    <header className="bg-background sticky top-0 z-30 border-b-2">
      {authPreview && (
        <div
          role="status"
          className="bg-primary text-primary-foreground flex min-h-8 items-center justify-center gap-2 border-b-2 px-4 text-center font-mono text-[0.65rem] font-bold tracking-[0.1em] uppercase"
        >
          <Radio className="size-3" aria-hidden="true" />
          Local preview session · provider sign-in bypassed; backend permissions
          still apply
        </div>
      )}

      <div className="flex min-h-16 items-center gap-3 px-3 sm:px-5">
        <Link
          href="/dashboard"
          className="inline-flex min-h-11 items-center lg:hidden"
          aria-label="ArdaNova home"
        >
          <ArdaNovaWordmark />
        </Link>

        <div className="ml-auto flex items-center gap-3">
          {user ? <NotificationBell /> : null}
          <NovaAssistant pathname={pathname} />
        </div>
      </div>
    </header>
  );
}
