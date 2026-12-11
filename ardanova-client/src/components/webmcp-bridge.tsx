"use client";

import { useEffect } from "react";
import { useSession } from "next-auth/react";

import { registerArdaNovaWebMcpTools } from "~/lib/webmcp";
import { api } from "~/trpc/react";

/**
 * Registers read-only Browser WebMCP (`navigator.modelContext`) tools only while
 * an authenticated NextAuth session is active and tears them down on sign-out.
 */
export function ArdaNovaWebMcpBridge() {
  const { status, data: session } = useSession();
  const utils = api.useUtils();
  const userId = session?.user?.id;

  useEffect(() => {
    if (status !== "authenticated" || !userId) return;
    return registerArdaNovaWebMcpTools({
      crawlFeed: ({ limit, cursor }) =>
        utils.feed.getPage.fetch({ limit, cursor }),
      listNotifications: ({ page, pageSize }) =>
        utils.notification.getAll.fetch({ page, pageSize }),
      getProfile: () => utils.profile.getMyProfile.fetch(),
      listProjects: ({ limit, page }) =>
        utils.project.getMyProjects.fetch({ limit, page }),
    });
  }, [status, userId, utils]);

  return null;
}
