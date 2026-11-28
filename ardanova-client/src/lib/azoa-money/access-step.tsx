"use client";
import { useEffect, useRef, useState } from "react";
import { useSession } from "next-auth/react";
import { useCustodialAccount, useMoneyContext } from "azoa-sdk/react";
import { api } from "~/trpc/react";
import { Button } from "~/components/ui/button";
import type { MemberHandoff, SignedAccessLink } from "./contracts";

function safeAccessHref(value: string | null | undefined): string | null {
  if (typeof value !== "string") return null;
  const trimmed = value.trim();
  if (!trimmed) return null;
  if (trimmed.startsWith("/") && !trimmed.startsWith("//")) return trimmed;
  try {
    const parsed = new URL(trimmed);
    if (parsed.username || parsed.password) return null;
    if (parsed.protocol === "https:") return parsed.href;
    if (
      parsed.protocol === "http:" &&
      (parsed.hostname === "localhost" ||
        parsed.hostname === "127.0.0.1" ||
        parsed.hostname === "[::1]")
    ) {
      return parsed.href;
    }
    return null;
  } catch {
    return null;
  }
}

export function AccountAccessStep({
  payout = false,
  onApproved,
}: {
  payout?: boolean;
  onApproved?: () => void;
}) {
  const { keyStore } = useMoneyContext();
  const { data: session } = useSession();
  const expectedSubject = session?.user?.id ?? "";
  const account = useCustodialAccount();
  const accountRef = useRef(account);
  accountRef.current = account;
  const [requestId, setRequestId] = useState<string | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  useEffect(() => {
    try {
      const saved = keyStore.read("member-handoff");
      if (saved && /^[A-Za-z0-9-]{1,128}$/u.test(saved)) setRequestId(saved);
    } catch {
      setProblem(
        "The setup reference could not be read. Try again before continuing.",
      );
    }
  }, [keyStore]);
  const accept = (value: MemberHandoff) => {
    try {
      keyStore.write("member-handoff", value.requestId);
      setRequestId(value.requestId);
      setProblem(null);
    } catch {
      setProblem(
        "The setup reference could not be saved. Check setup status before starting again.",
      );
    }
  };
  const begin = api.money.createHandoff.useMutation({ onSuccess: accept });
  const resend = api.money.resendHandoff.useMutation({ onSuccess: accept });
  const [mintedLink, setMintedLink] = useState<SignedAccessLink | null>(null);
  const [copiedUrl, setCopiedUrl] = useState(false);
  const mintAccessLink = api.money.mintAccessLink.useMutation({
    onSuccess: (link) => {
      setMintedLink(link);
      setCopiedUrl(false);
    },
  });
  const status = api.money.getHandoff.useQuery(
    { id: requestId ?? "", expectedSubject },
    {
      enabled: Boolean(requestId),
      retry: false,
      refetchInterval: (query) =>
        query.state.data?.status === "pending" ||
        query.state.data?.status === "approving"
          ? 5000
          : false,
    },
  );
  const stage = status.data?.status;
  const expired = Boolean(
    status.data && Date.parse(status.data.expiresAt) <= Date.now(),
  );
  useEffect(() => {
    if (stage === "approved") {
      void accountRef.current.refresh();
      onApproved?.();
    }
  }, [stage, onApproved]);
  const needsConsent = account.gate === "revoked";
  if (!payout && !needsConsent && !requestId) return null;
  if (account.gate === "loading")
    return <p role="status">Checking account access.</p>;
  const busy = begin.isPending || resend.isPending || mintAccessLink.isPending;
  const safeDirectUrl = safeAccessHref(
    mintedLink?.signedUrl ?? status.data?.signedAccessUrl,
  );
  const handleCopyAccessUrl = async (url: string) => {
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(url);
        setCopiedUrl(true);
      } catch {
        setCopiedUrl(false);
      }
    }
  };
  return (
    <section
      className="border-border space-y-3 border p-5"
      aria-label="Secure account access"
    >
      <h2 className="font-mono text-lg font-semibold">Secure account access</h2>
      {requestId ? (
        <>
          <p role="status">
            {!status.data
              ? "Checking your access request."
              : stage === "approved"
                ? "Request approved. Current account access and your bank destination are checked separately."
                : expired && stage === "pending"
                  ? "This access request expired. Start a new setup request."
                  : stage === "declined"
                    ? "Permission was declined. Review account status before continuing."
                    : "Your access link is saved. Open or copy a signed ride-along link below whenever you are ready."}
          </p>
          {status.data?.delivery === "operator_stub" && !safeDirectUrl ? (
            <p className="text-muted-foreground text-sm">
              Direct email dispatch is queued locally. Mint a signed ride-along
              link below for immediate secure access, and keep it private.
            </p>
          ) : null}
          {safeDirectUrl ? (
            <div className="border-border bg-muted/20 flex flex-wrap items-center gap-2 border p-3">
              <a
                href={safeDirectUrl}
                target="_blank"
                rel="noopener noreferrer"
                className="font-mono text-xs underline"
              >
                Open signed access link
              </a>
              <Button
                variant="outline"
                size="sm"
                onClick={() => void handleCopyAccessUrl(safeDirectUrl)}
              >
                {copiedUrl ? "Link copied" : "Copy link"}
              </Button>
              {mintedLink?.deferralStatus === "deferred_credentials" ? (
                <span className="text-muted-foreground font-mono text-xs">
                  Signed locally while vendor credentials finish provisioning
                </span>
              ) : null}
            </div>
          ) : null}
          {status.data ? (
            <p className="text-muted-foreground text-sm">
              Access request expires{" "}
              {new Date(status.data.expiresAt).toLocaleString()}.
            </p>
          ) : null}
          <div className="flex flex-wrap gap-2">
            <Button
              variant="outline"
              disabled={busy || (stage === "approving" && !expired)}
              onClick={() => {
                if (expired || stage === "approved" || stage === "declined")
                  begin.mutate({ expectedSubject });
                else if (requestId)
                  resend.mutate({ id: requestId, expectedSubject });
              }}
            >
              {expired || stage === "approved" || stage === "declined"
                ? "Start new setup"
                : "Request a new link"}
            </Button>
            <Button
              variant="outline"
              disabled={busy || !expectedSubject}
              onClick={() =>
                mintAccessLink.mutate({
                  expectedSubject,
                  scope: payout ? "cash_out" : "consent",
                  returnUrl:
                    typeof window !== "undefined"
                      ? window.location.pathname
                      : undefined,
                })
              }
            >
              Mint signed access link
            </Button>
            <Button
              variant="outline"
              disabled={status.isFetching}
              onClick={() => {
                void status.refetch();
                void account.refresh();
              }}
            >
              Check setup status
            </Button>
          </div>
        </>
      ) : (
        <>
          <p>
            Set up account access and your payout destination on the secure
            account page, or mint a scoped ride-along link directly from here.
          </p>
          <div className="flex flex-wrap gap-2">
            <Button
              disabled={busy || !account.account}
              onClick={() => begin.mutate({ expectedSubject })}
            >
              Continue secure setup
            </Button>
            <Button
              variant="outline"
              disabled={busy || !expectedSubject}
              onClick={() =>
                mintAccessLink.mutate({
                  expectedSubject,
                  scope: payout ? "cash_out" : "consent",
                  returnUrl:
                    typeof window !== "undefined"
                      ? window.location.pathname
                      : undefined,
                })
              }
            >
              Mint signed access link
            </Button>
          </div>
          {safeDirectUrl ? (
            <div className="border-border bg-muted/20 flex flex-wrap items-center gap-2 border p-3">
              <a
                href={safeDirectUrl}
                target="_blank"
                rel="noopener noreferrer"
                className="font-mono text-xs underline"
              >
                Open signed access link
              </a>
              <Button
                variant="outline"
                size="sm"
                onClick={() => void handleCopyAccessUrl(safeDirectUrl)}
              >
                {copiedUrl ? "Link copied" : "Copy link"}
              </Button>
            </div>
          ) : null}
        </>
      )}
      {problem ||
      begin.error ||
      resend.error ||
      status.error ||
      mintAccessLink.error ? (
        <p role="alert">
          {problem ??
            "Setup could not be confirmed. Keep the current reference and check again."}
        </p>
      ) : null}
    </section>
  );
}
