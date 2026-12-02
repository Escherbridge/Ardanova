import { SessionProvider } from "next-auth/react";
import { headers } from "next/headers";
import { redirect } from "next/navigation";

import Link from "next/link";

import { AppSidebar } from "~/components/app-sidebar";
import { AppTopbar } from "~/components/app-topbar";
import { MobileBottomNav } from "~/components/mobile-bottom-nav";
import { EscherbridgeProjects } from "~/components/brand/escherbridge-projects";
import {
  ARDANOVA_REQUEST_PATH_HEADER,
  buildSignInHref,
  normalizeInternalCallbackUrl,
} from "~/lib/auth-navigation";
import { authForPage, isDevelopmentAuthPreviewEnabled } from "~/server/auth";
import { cn } from "~/lib/utils";

export default async function AuthenticatedLayout({
  children,
  wide,
}: {
  children: React.ReactNode;
  /** Full-width workspaces include chats, task boards, and other dense artifacts. */
  wide?: boolean;
}) {
  const session = await authForPage();

  if (!session) {
    const requestHeaders = await headers();
    const callbackUrl = normalizeInternalCallbackUrl(
      requestHeaders.get(ARDANOVA_REQUEST_PATH_HEADER) ?? undefined,
    );
    redirect(buildSignInHref(callbackUrl));
  }

  return (
    <SessionProvider
      session={session}
      refetchOnWindowFocus={!isDevelopmentAuthPreviewEnabled}
    >
      <div className="bg-background flex min-h-screen" data-workspace-shell>
        <a className="skip-link" href="#workspace-content">
          Skip to workspace
        </a>
        <AppSidebar
          user={session.user}
          authPreview={isDevelopmentAuthPreviewEnabled}
        />
        {/* Fixed, so DOM order is only tab order: before <main>, Menu is one Tab away. */}
        <MobileBottomNav
          user={session.user}
          authPreview={isDevelopmentAuthPreviewEnabled}
        />
        <div className="flex min-w-0 flex-1 flex-col pb-[calc(3rem+env(safe-area-inset-bottom))] lg:pb-0">
          <AppTopbar
            user={session.user}
            authPreview={isDevelopmentAuthPreviewEnabled}
          />
          <main
            id="workspace-content"
            tabIndex={-1}
            className={cn(
              "w-full min-w-0 flex-1",
              wide ? "p-0" : "mx-auto max-w-[96rem] px-4 pb-12 sm:px-6 lg:px-8",
            )}
          >
            {children}
          </main>
          <footer className="border-border border-t px-4 py-4 sm:px-6 lg:px-8">
            <nav
              aria-label="Legal"
              className="flex flex-wrap gap-x-6 gap-y-2 text-sm"
            >
              <Link
                className="inline-flex min-h-11 items-center underline-offset-4 hover:underline"
                href="/terms"
              >
                Terms of use
              </Link>
              <Link
                className="inline-flex min-h-11 items-center underline-offset-4 hover:underline"
                href="/privacy"
              >
                Privacy notice
              </Link>
            </nav>
            <EscherbridgeProjects
              className="mt-4 max-w-3xl"
              linkClassName="underline-offset-4 hover:underline"
            />
          </footer>
        </div>
      </div>
    </SessionProvider>
  );
}
