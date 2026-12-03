"use client";
import { useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useSession } from "next-auth/react";
import { api } from "~/trpc/react";
import { buildSignInHref } from "~/lib/auth-navigation";
import type { LinkConfirmOutcome } from "./contracts";
import { LINK_REFUSAL_COPY, type LinkRecovery } from "./verification-status";

const VERIFICATION_PATH = "/settings/verification";

type Phase =
  | { kind: "idle" }
  | { kind: "waiting" }
  | { kind: "signed_out" }
  | { kind: "confirming" }
  | { kind: "done"; outcome: LinkConfirmOutcome };

/** Reads `link_code` once and removes it from the address bar before anything else runs. */
function takeLinkCode(): string | null {
  const url = new URL(window.location.href);
  const code = url.searchParams.get("link_code");
  if (code === null) return null;
  url.searchParams.delete("link_code");
  window.history.replaceState(
    window.history.state,
    "",
    `${url.pathname}${url.search}${url.hash}`,
  );
  return code;
}

// No verify_email entry: the app has no email-verification page, so that recovery is a sentence only.
const RECOVERY_LINKS: Partial<
  Record<LinkRecovery, { label: string; href: string }>
> = {
  start_again: { label: "Start again", href: VERIFICATION_PATH },
  sign_in: { label: "Sign in", href: buildSignInHref(VERIFICATION_PATH) },
  support: { label: "Contact support", href: "/contact" },
};

function Recovery({ recovery }: { recovery: LinkRecovery }) {
  const entry = RECOVERY_LINKS[recovery];
  if (!entry) return null;
  const { label, href } = entry;
  return (
    <Link className="inline-flex min-h-11 items-center underline" href={href}>
      {label}
    </Link>
  );
}

/**
 * Finishes connecting an existing AZOA account when the node returns with `?link_code=`.
 * The code lives only in a local variable: stripped from the URL, sent once for the
 * signed-in member, never stored, rendered or logged.
 */
export function AzoaLinkReturn() {
  const { status } = useSession();
  const utils = api.useUtils();
  const [phase, setPhase] = useState<Phase>({ kind: "idle" });
  const pendingCode = useRef<string | null>(null);
  const started = useRef(false);

  useEffect(() => {
    if (!started.current) {
      started.current = true;
      pendingCode.current = takeLinkCode();
      if (pendingCode.current !== null) setPhase({ kind: "waiting" });
    }
    if (status === "loading" || pendingCode.current === null) return;
    const code = pendingCode.current;
    pendingCode.current = null;
    if (status !== "authenticated") {
      setPhase({ kind: "signed_out" });
      return;
    }
    if (code === "") {
      setPhase({
        kind: "done",
        outcome: { outcome: "refused", reason: "link_code_invalid" },
      });
      return;
    }
    setPhase({ kind: "confirming" });
    utils.client.money.confirmAzoaLink
      .mutate({ code })
      .then((outcome) => setPhase({ kind: "done", outcome }))
      .catch(() =>
        setPhase({
          kind: "done",
          outcome: { outcome: "refused", reason: "unconfirmed" },
        }),
      );
  }, [status, utils]);

  if (phase.kind === "idle") return null;
  if (phase.kind === "waiting" || phase.kind === "confirming")
    return <p role="status">Connecting your AZOA account.</p>;
  if (phase.kind === "signed_out")
    return (
      <div role="alert" className="border-border space-y-2 border-2 p-4">
        <p>Sign in to finish connecting your AZOA account, then start again.</p>
        <Recovery recovery="sign_in" />
      </div>
    );
  if (phase.outcome.outcome === "linked")
    return (
      <div role="status" className="border-success space-y-2 border-2 p-4">
        <p>Your AZOA account is connected.</p>
        <Link
          className="inline-flex min-h-11 items-center underline"
          href={VERIFICATION_PATH}
        >
          Check your verification
        </Link>
      </div>
    );
  const copy = LINK_REFUSAL_COPY[phase.outcome.reason];
  return (
    <div role="alert" className="border-destructive space-y-2 border-2 p-4">
      <p>{copy.sentence}</p>
      <Recovery recovery={copy.recovery} />
    </div>
  );
}
