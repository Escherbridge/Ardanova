import type { Metadata } from "next";

import { AgentAccessPanel } from "~/components/agent-access/agent-access-panel";

export const metadata: Metadata = { title: "Agent access" };
export const dynamic = "force-dynamic";

export default function AgentAccessSettingsPage() {
  return (
    <div className="container mx-auto max-w-3xl space-y-8 py-8">
      <div className="border-border space-y-2 border-b-2 pb-6">
        <h1 className="font-mono text-2xl font-bold tracking-tight uppercase">
          Agent Access (MCP &amp; WebMCP)
        </h1>
        <p className="text-muted-foreground text-sm">
          Create scoped bearer credentials for external MCP clients and inspect
          browser WebMCP tool exposure for your ArdaNova session.
        </p>
      </div>
      <AgentAccessPanel />
    </div>
  );
}
