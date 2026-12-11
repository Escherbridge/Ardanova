"use client";

import { useEffect, useState } from "react";
import { toast } from "sonner";

import { Badge } from "~/components/ui/badge";
import { Button } from "~/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "~/components/ui/card";
import { Checkbox } from "~/components/ui/checkbox";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "~/components/ui/dialog";
import { Input } from "~/components/ui/input";
import { Label } from "~/components/ui/label";
import { describeMutationError } from "~/components/ui/query-error-copy";
import { QueryErrorState } from "~/components/ui/query-error-state";
import {
  AGENT_SCOPE_META,
  AGENT_SCOPES,
  type AgentScope,
} from "~/lib/agent-scopes";
import { ARDANOVA_WEBMCP_TOOL_NAMES, isWebMcpSupported } from "~/lib/webmcp";
import { api } from "~/trpc/react";

interface ListedAgentToken {
  id: string;
  label: string;
  tokenPrefix: string;
  scopes: string[];
  expiresAt: string | Date;
  lastUsedAt: string | Date | null;
  revokedAt: string | Date | null;
  createdAt: string | Date;
}

export function AgentAccessPanel() {
  const utils = api.useUtils();
  const listQuery = api.agentAccess.list.useQuery(undefined, { retry: false });

  const [origin, setOrigin] = useState("https://ardanova.com");
  const [webMcpActive, setWebMcpActive] = useState(false);
  const [label, setLabel] = useState("");
  const [expiresInDays, setExpiresInDays] = useState("30");
  const [selectedScopes, setSelectedScopes] = useState<AgentScope[]>([
    "feed:read",
    "notifications:read",
    "profile:read",
    "projects:read",
  ]);
  const [revealedSecret, setRevealedSecret] = useState<{
    id: string;
    token: string;
  } | null>(null);
  const [formError, setFormError] = useState<string | null>(null);
  const [confirmRevoke, setConfirmRevoke] = useState<ListedAgentToken | null>(
    null,
  );

  useEffect(() => {
    setOrigin(window.location.origin);
    setWebMcpActive(isWebMcpSupported());
  }, []);

  const mintMutation = api.agentAccess.mint.useMutation({
    onSuccess: async (data) => {
      setLabel("");
      setFormError(null);
      setRevealedSecret({ id: data.token.id, token: data.rawToken });
      await utils.agentAccess.list.invalidate();
      toast.success(
        "Agent credential created — copy it now, it is only shown once.",
      );
    },
    onError: (err) => {
      setFormError(describeMutationError(err, "create that agent credential"));
    },
  });

  const revokeMutation = api.agentAccess.revoke.useMutation({
    onSuccess: async (_res, vars) => {
      setRevealedSecret((curr) => (curr?.id === vars.id ? null : curr));
      await utils.agentAccess.list.invalidate();
      toast.success("Agent credential revoked.");
    },
    onError: (err) => {
      toast.error(describeMutationError(err, "revoke that agent credential"));
    },
  });

  const mcpUrl = `${origin.replace(/\/+$/, "")}/api/mcp`;
  const claudeCommand = `claude mcp add --transport http ardanova ${mcpUrl} --header "Authorization: Bearer <agent_key>"`;

  const toggleScope = (scope: AgentScope) => {
    setSelectedScopes((curr) =>
      curr.includes(scope)
        ? curr.filter((item) => item !== scope)
        : [...curr, scope],
    );
  };

  const handleMint = (e: React.FormEvent) => {
    e.preventDefault();
    if (!label.trim()) {
      setFormError("Enter a credential label first.");
      return;
    }
    if (selectedScopes.length === 0) {
      setFormError("Select at least one permission scope.");
      return;
    }
    setFormError(null);
    const parsedDays = Number.parseInt(expiresInDays, 10);
    const clampedDays = Number.isFinite(parsedDays)
      ? Math.min(90, Math.max(1, parsedDays))
      : 30;
    mintMutation.mutate({
      label: label.trim(),
      scopes: selectedScopes,
      expiresInDays: clampedDays,
    });
  };

  const copyText = async (value: string, successLabel: string) => {
    if (!navigator.clipboard?.writeText) {
      toast.error(
        "Clipboard access unavailable — select and copy the value manually.",
      );
      return;
    }
    try {
      await navigator.clipboard.writeText(value);
      toast.success(successLabel);
    } catch {
      toast.error(
        "Browser denied clipboard access — select and copy the value manually.",
      );
    }
  };

  const tokens = (listQuery.data?.items ?? []) as ListedAgentToken[];

  return (
    <div className="space-y-8">
      <Card className="border-border border-2">
        <CardHeader className="border-border border-b-2">
          <CardTitle className="font-mono text-base uppercase">
            Streamable HTTP MCP Endpoint
          </CardTitle>
        </CardHeader>
        <CardContent className="space-y-4 pt-6">
          <div className="space-y-2">
            <Label htmlFor="ardanova-mcp-url">Server URL</Label>
            <div className="flex items-center gap-2">
              <code
                id="ardanova-mcp-url"
                className="border-border bg-muted/40 flex-1 border-2 px-3 py-2 font-mono text-xs break-all"
              >
                {mcpUrl}
              </code>
              <Button
                type="button"
                variant="outline"
                className="min-h-11"
                onClick={() => void copyText(mcpUrl, "MCP endpoint copied.")}
              >
                Copy URL
              </Button>
            </div>
          </div>

          <div className="space-y-2">
            <p className="text-muted-foreground text-xs">
              Connect Claude Code or any MCP Streamable HTTP client with your
              bearer key:
            </p>
            <div className="flex items-center gap-2">
              <code className="border-border bg-muted/40 flex-1 border px-3 py-2 font-mono text-xs break-all">
                {claudeCommand}
              </code>
              <Button
                type="button"
                variant="outline"
                className="min-h-11"
                onClick={() =>
                  void copyText(claudeCommand, "MCP CLI command copied.")
                }
              >
                Copy CLI
              </Button>
            </div>
          </div>
        </CardContent>
      </Card>

      <Card className="border-border border-2">
        <CardHeader className="border-border border-b-2">
          <CardTitle className="font-mono text-base uppercase">
            Issue Scoped Agent Credential
          </CardTitle>
        </CardHeader>
        <CardContent className="space-y-4 pt-6">
          {formError && (
            <div
              role="alert"
              className="border-destructive bg-destructive/10 text-destructive border-2 p-3 text-sm font-medium"
            >
              {formError}
            </div>
          )}

          {revealedSecret && (
            <div
              role="status"
              className="border-warning bg-warning/10 space-y-2 border-2 p-4"
            >
              <div className="flex flex-wrap items-center justify-between gap-2">
                <p className="text-sm font-semibold">
                  Agent credential — shown once, copy now
                </p>
                <Button
                  type="button"
                  variant="ghost"
                  size="sm"
                  className="min-h-11"
                  onClick={() => setRevealedSecret(null)}
                >
                  Dismiss
                </Button>
              </div>
              <div className="flex items-center gap-2">
                <code className="border-border bg-background flex-1 border-2 px-3 py-2 font-mono text-xs break-all">
                  {revealedSecret.token}
                </code>
                <Button
                  type="button"
                  variant="outline"
                  className="min-h-11"
                  onClick={() =>
                    void copyText(revealedSecret.token, "Agent key copied.")
                  }
                >
                  Copy key
                </Button>
              </div>
            </div>
          )}

          <form onSubmit={handleMint} className="space-y-4">
            <div className="grid gap-4 sm:grid-cols-3">
              <div className="space-y-1.5 sm:col-span-2">
                <Label htmlFor="agent-token-label">Label *</Label>
                <Input
                  id="agent-token-label"
                  value={label}
                  onChange={(e) => setLabel(e.target.value)}
                  placeholder="Claude Research Crawler"
                  maxLength={120}
                  required
                />
              </div>
              <div className="space-y-1.5">
                <Label htmlFor="agent-token-days">Expires in (days)</Label>
                <Input
                  id="agent-token-days"
                  type="number"
                  min={1}
                  max={90}
                  value={expiresInDays}
                  onChange={(e) => setExpiresInDays(e.target.value)}
                />
              </div>
            </div>

            <fieldset className="space-y-2">
              <legend className="text-sm font-medium">
                Permission scopes *
              </legend>
              <div className="grid gap-2">
                {AGENT_SCOPES.map((scope) => {
                  const meta = AGENT_SCOPE_META[scope];
                  const checkboxId = `agent-scope-${scope.replace(":", "-")}`;
                  const checked = selectedScopes.includes(scope);
                  return (
                    <div
                      key={scope}
                      className="border-border flex min-h-11 items-start gap-3 border px-3 py-2"
                    >
                      <Checkbox
                        id={checkboxId}
                        checked={checked}
                        onCheckedChange={() => toggleScope(scope)}
                        className="shrink-0"
                      />
                      <div className="space-y-0.5">
                        <Label
                          htmlFor={checkboxId}
                          className="cursor-pointer font-mono text-xs uppercase"
                        >
                          {scope} · {meta.label}
                        </Label>
                        <p className="text-muted-foreground text-xs">
                          {meta.description}
                        </p>
                      </div>
                    </div>
                  );
                })}
              </div>
              {selectedScopes.length === 0 && (
                <p className="text-destructive text-xs">
                  Select at least one permission scope.
                </p>
              )}
            </fieldset>

            <Button
              type="submit"
              className="min-h-11"
              disabled={
                mintMutation.isPending ||
                !label.trim() ||
                selectedScopes.length === 0
              }
            >
              {mintMutation.isPending ? "Creating…" : "Create agent credential"}
            </Button>
          </form>
        </CardContent>
      </Card>

      <Card className="border-border border-2">
        <CardHeader className="border-border border-b-2">
          <CardTitle className="font-mono text-base uppercase">
            Issued Agent Credentials ({tokens.length})
          </CardTitle>
        </CardHeader>
        <CardContent className="pt-6">
          {listQuery.isLoading ? (
            <p className="text-muted-foreground text-sm">
              Loading credentials…
            </p>
          ) : listQuery.error ? (
            <QueryErrorState
              title="Your agent credentials could not be loaded"
              error={listQuery.error}
              onRetry={() => void listQuery.refetch()}
            />
          ) : tokens.length === 0 ? (
            <p className="text-muted-foreground text-sm">
              No agent credentials created yet. Create one above to connect an
              authenticated MCP client.
            </p>
          ) : (
            <ul className="space-y-3">
              {tokens.map((tok) => {
                const isRevoked = tok.revokedAt !== null;
                const isExpired =
                  !isRevoked && new Date(tok.expiresAt).getTime() <= Date.now();
                return (
                  <li
                    key={tok.id}
                    className="border-border flex flex-wrap items-center justify-between gap-3 border-2 p-4"
                  >
                    <div className="min-w-0 space-y-1.5">
                      <div className="flex flex-wrap items-center gap-2">
                        <span className="font-semibold">{tok.label}</span>
                        <Badge
                          variant={
                            isRevoked || isExpired ? "secondary" : "default"
                          }
                        >
                          {isRevoked
                            ? "Revoked"
                            : isExpired
                              ? "Expired"
                              : "Active"}
                        </Badge>
                      </div>
                      <p className="text-muted-foreground font-mono text-xs">
                        Prefix {tok.tokenPrefix}… · expires{" "}
                        {new Date(tok.expiresAt).toLocaleDateString()}
                        {tok.lastUsedAt
                          ? ` · last used ${new Date(tok.lastUsedAt).toLocaleString()}`
                          : " · never used"}
                      </p>
                      <div className="flex flex-wrap gap-1.5">
                        {tok.scopes.map((s) => (
                          <Badge
                            key={s}
                            variant="outline"
                            className="font-mono text-xs"
                          >
                            {s}
                          </Badge>
                        ))}
                      </div>
                    </div>
                    {!isRevoked && (
                      <Button
                        type="button"
                        variant="outline"
                        className="text-destructive min-h-11"
                        disabled={revokeMutation.isPending}
                        onClick={() => setConfirmRevoke(tok)}
                      >
                        Revoke
                      </Button>
                    )}
                  </li>
                );
              })}
            </ul>
          )}
        </CardContent>
      </Card>

      <Card className="border-border border-2">
        <CardHeader className="border-border border-b-2">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <CardTitle className="font-mono text-base uppercase">
              Browser WebMCP (navigator.modelContext)
            </CardTitle>
            <Badge variant={webMcpActive ? "default" : "secondary"}>
              {webMcpActive ? "Active in browser" : "Unavailable"}
            </Badge>
          </div>
        </CardHeader>
        <CardContent className="space-y-3 pt-6">
          <p className="text-muted-foreground text-sm">
            Compatible AI browsers receive read-only ArdaNova tools for the
            duration of your signed-in session and lose access immediately on
            logout.
          </p>
          <ul className="flex flex-wrap gap-2">
            {ARDANOVA_WEBMCP_TOOL_NAMES.map((toolName) => (
              <li key={toolName}>
                <code className="border-border bg-muted/40 inline-block border px-2 py-1 font-mono text-xs">
                  {toolName}
                </code>
              </li>
            ))}
          </ul>
        </CardContent>
      </Card>

      <Dialog
        open={confirmRevoke !== null}
        onOpenChange={(open) => {
          if (!open) setConfirmRevoke(null);
        }}
      >
        <DialogContent>
          <DialogHeader>
            <DialogTitle>
              Revoke agent credential {confirmRevoke?.label ?? ""}?
            </DialogTitle>
            <DialogDescription>
              Any AI client authenticating with prefix{" "}
              <code>{confirmRevoke?.tokenPrefix}…</code> will receive 401
              Unauthorized immediately.
            </DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <Button
              type="button"
              variant="outline"
              className="min-h-11"
              onClick={() => setConfirmRevoke(null)}
            >
              Cancel
            </Button>
            <Button
              type="button"
              variant="destructive"
              className="min-h-11"
              disabled={revokeMutation.isPending}
              onClick={() => {
                if (!confirmRevoke) return;
                revokeMutation.mutate(
                  { id: confirmRevoke.id },
                  { onSettled: () => setConfirmRevoke(null) },
                );
              }}
            >
              {revokeMutation.isPending ? "Revoking…" : "Revoke credential"}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </div>
  );
}
