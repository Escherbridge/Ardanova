"use client";
import { useCallback, useMemo, useState, type ReactNode } from "react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { useSession } from "next-auth/react";
import {
  AddFundsForm,
  BalanceSummary,
  KycStep,
  SellUnitsForm,
  WithdrawForm,
  useCustodialAccount,
  useMoneyContext,
} from "azoa-sdk/react";
import {
  IDENTITY_VERIFICATION_FINISH_SETUP,
  IDENTITY_VERIFICATION_TEST_MODE,
  describeIdentityVerificationProblem,
} from "~/components/azoa/account-setup-copy";
import { api } from "~/trpc/react";
import { normalizeInternalReturnTo } from "~/lib/auth-navigation";
import { ArdaMoneyProvider } from "./provider";
import { describeStepError, safeAccessHref } from "./access-step";
import { AccountAccessGate } from "./handoff-step-gate";
import { AzoaLinkReturn } from "./link-return";
import { ArdaConsentStatus } from "./consent-status";
import { ArdaMoneyGate } from "./money-gate";
import { IdentityVerification } from "./identity-verification";
import { OpenCashOutCheck } from "./open-cash-out";
import { ardaMoneySlots } from "./slots";
import {
  describeMemberVerification,
  resolveMemberVerificationInput,
  safeKycRedirectUrl,
} from "./verification-status";
import { readCashOutState } from "~/components/ui/query-error-copy";
import type { MoneyHolding } from "./contracts";

function PageFrame({
  title,
  children,
}: {
  title: string;
  children: ReactNode;
}) {
  return (
    <div className="mx-auto max-w-3xl min-w-0 space-y-6 py-6 break-words">
      <Link
        className="inline-flex min-h-11 items-center text-sm underline"
        href="/portfolio"
      >
        Portfolio
      </Link>
      <h1 className="font-mono text-2xl font-semibold">{title}</h1>
      {children}
    </div>
  );
}

export function AddFundsScreen() {
  const params = useSearchParams();
  return (
    <PageFrame title="Add funds">
      <ArdaMoneyProvider>
        <AccountAccessGate />
        <ArdaMoneyGate>
          <AddFundsForm
            currencyCode="USD"
            presets={[1000, 2500, 5000, 10000, 25000]}
            min={100}
            max={1000000}
            returnedIntentId={params.get("intent")}
          />
        </ArdaMoneyGate>
        <Link
          className="inline-flex min-h-11 items-center underline"
          href="/settings/verification?returnTo=%2Fportfolio%2Fadd-funds"
        >
          Account setup
        </Link>
      </ArdaMoneyProvider>
    </PageFrame>
  );
}

export function VerificationScreen() {
  const params = useSearchParams();
  const candidate = normalizeInternalReturnTo(
    params.get("returnTo") ?? undefined,
  );
  const returnTo = candidate?.startsWith("/settings/verification")
    ? "/portfolio"
    : (candidate ?? "/portfolio");
  const [savedHandoffs, setSavedHandoffs] = useState(0);
  return (
    <PageFrame title="Account setup">
      <ArdaMoneyProvider>
        <AccountAccessGate key={savedHandoffs} chosen={savedHandoffs > 0} />
        <VerificationSteps
          onHandoffSaved={() => setSavedHandoffs((count) => count + 1)}
        />
      </ArdaMoneyProvider>
      <Link
        className="inline-flex min-h-11 items-center underline"
        href={returnTo}
      >
        Return to your work
      </Link>
    </PageFrame>
  );
}

export function WithdrawScreen({
  salesOnly = false,
}: { salesOnly?: boolean } = {}) {
  const params = useSearchParams();
  const { data: session } = useSession();
  const expectedSubject = session?.user?.id ?? "";
  const holdings = api.money.sellable.useQuery(
    { expectedSubject },
    { enabled: Boolean(expectedSubject), retry: false },
  );
  const [selected, setSelected] = useState("");
  const [revision, setRevision] = useState(0);
  const refresh = useCallback(() => setRevision((value) => value + 1), []);
  const requested = params.get("configId");
  const options =
    holdings.data?.filter((row) => row.holderClass !== null) ?? [];
  const selection =
    selected ||
    options.find((row) => row.projectTokenConfigId === requested)
      ?.projectTokenConfigId;
  const chosen =
    options.find(
      (row) => `${row.projectTokenConfigId}:${row.holderClass}` === selected,
    ) ??
    options.find((row) => row.projectTokenConfigId === selection) ??
    options[0];
  const holding = useMemo<MoneyHolding | undefined>(
    () =>
      chosen?.holderClass
        ? {
            projectTokenConfigId: chosen.projectTokenConfigId,
            holderClass: chosen.holderClass,
          }
        : undefined,
    [chosen?.projectTokenConfigId, chosen?.holderClass],
  );
  return (
    <PageFrame title={salesOnly ? "Sell units" : "Cash out"}>
      <AzoaLinkReturn />
      <ArdaMoneyProvider holding={holding}>
        <AccountAccessGate payout={!salesOnly} onApproved={refresh} />
        <ArdaMoneyGate>
          {!salesOnly ? (
            <>
              <BalanceSummary />
              <OpenCashOutCheck />
              <WithdrawForm key={revision} />
            </>
          ) : null}
          {holding ? (
            <section className="space-y-3">
              <label className="block text-sm" htmlFor="sale-holding">
                Project holding
              </label>
              <select
                id="sale-holding"
                className="border-border bg-background min-h-11 w-full border p-2"
                value={`${holding.projectTokenConfigId}:${holding.holderClass}`}
                onChange={(event) => setSelected(event.target.value)}
              >
                {options.map((row) => (
                  <option
                    key={`${row.projectTokenConfigId}:${row.holderClass}`}
                    value={`${row.projectTokenConfigId}:${row.holderClass}`}
                  >
                    {row.unitName} ({row.holderClass?.toLowerCase()})
                  </option>
                ))}
              </select>
              <SellUnitsForm
                key={`${holding.projectTokenConfigId}:${holding.holderClass}`}
              />
            </section>
          ) : holdings.error ? (
            !salesOnly ? (
              <ardaMoneySlots.Alert tone="info">
                Project unit sales are temporarily unavailable; cash withdrawals
                above remain active.
              </ardaMoneySlots.Alert>
            ) : (
              <ardaMoneySlots.Alert tone="error">
                Project holdings could not be loaded. This does not mean you
                have none.
              </ardaMoneySlots.Alert>
            )
          ) : holdings.isLoading ? (
            <p role="status">Loading project holdings.</p>
          ) : (
            <p>No project holdings are available to sell.</p>
          )}
        </ArdaMoneyGate>
        <Link
          className="inline-flex min-h-11 items-center underline"
          href="/settings/verification?returnTo=%2Fportfolio%2Fwithdraw"
        >
          Account setup
        </Link>
      </ArdaMoneyProvider>
    </PageFrame>
  );
}

function VerificationSteps({ onHandoffSaved }: { onHandoffSaved: () => void }) {
  const account = useCustodialAccount();
  const { keyStore } = useMoneyContext();
  const { data: session } = useSession();
  const expectedSubject = session?.user?.id ?? "";
  const [handoffNotice, setHandoffNotice] = useState<string | null>(null);
  const verificationRead = api.money.verificationRead.useQuery(
    { expectedSubject },
    { enabled: Boolean(expectedSubject), retry: false },
  );
  const eligibility = api.money.handoffEligibility.useQuery(
    { expectedSubject },
    { enabled: Boolean(expectedSubject), retry: false },
  );
  const [kycNotice, setKycNotice] = useState<string | null>(null);
  // AZOA-owned KYC: the browser goes only to the address the node returned (fail closed).
  const beginKyc = api.money.beginKyc.useMutation({
    onSuccess: (kyc) => {
      const nodeUrl = safeKycRedirectUrl(kyc.verificationUrl);
      if (nodeUrl) {
        window.location.assign(nodeUrl);
        return;
      }
      // Development simulation has no hosted page by design; retrying cannot produce one.
      setKycNotice(
        kyc.developmentSimulation
          ? IDENTITY_VERIFICATION_TEST_MODE
          : "Identity verification didn't return a link. Try again in a moment.",
      );
    },
  });
  // The node link for an account the member already has; the page it opens offers the sign-in.
  const beginHandoff = api.money.createHandoff.useMutation({
    onSuccess: (handoff) => {
      try {
        keyStore.write("member-handoff", handoff.requestId);
      } catch {
        setHandoffNotice(
          "The setup reference could not be saved. Try again before continuing.",
        );
        return;
      }
      const nodeUrl = safeAccessHref(handoff.signedAccessUrl);
      if (nodeUrl) {
        window.location.assign(nodeUrl);
        return;
      }
      setHandoffNotice(
        "Your setup link is saved. Continue under Secure account access.",
      );
      onHandoffSaved();
    },
  });
  const read = verificationRead.data;
  const { input, providerNotConnected } = resolveMemberVerificationInput({
    read,
    accountKycStatus: account.account?.kycStatus,
  });
  const verification = describeMemberVerification(input);
  const cashOut = api.money.cashOutAvailability.useQuery(
    { expectedSubject },
    {
      enabled: Boolean(expectedSubject) && account.gate === "ready",
      retry: false,
    },
  );
  const cashOutState = readCashOutState({
    isLoading: cashOut.isLoading,
    error: cashOut.error,
    available: cashOut.data?.available,
  });
  return (
    <>
      {account.gate === "ready" ? (
        <ardaMoneySlots.Alert tone="success">
          {cashOutState === "available"
            ? "Your account is ready."
            : cashOutState === "unavailable"
              ? "Your account is set up. Cashing out isn't available on this node yet."
              : "Your account is set up."}
        </ardaMoneySlots.Alert>
      ) : account.gate === "revoked" || providerNotConnected ? null : (
        <KycStep />
      )}
      {expectedSubject ? (
        <div className="space-y-2">
          {beginKyc.error
            ? (() => {
                const problem = describeIdentityVerificationProblem({
                  beginKycError: beginKyc.error,
                });
                return (
                  <ardaMoneySlots.Alert tone="error">
                    {problem}
                    {problem === IDENTITY_VERIFICATION_FINISH_SETUP ? (
                      <>
                        {" "}
                        <Link href="/dashboard/profile" className="underline">
                          Account setup
                        </Link>
                      </>
                    ) : null}
                  </ardaMoneySlots.Alert>
                );
              })()
            : null}
          {kycNotice ? (
            <ardaMoneySlots.Alert tone="error">{kycNotice}</ardaMoneySlots.Alert>
          ) : null}
          {beginHandoff.error ? (
            <ardaMoneySlots.Alert tone="error">
              {describeStepError(beginHandoff.error, "begin", false).message}
            </ardaMoneySlots.Alert>
          ) : null}
          {handoffNotice ? (
            <ardaMoneySlots.Alert tone="info">
              {handoffNotice}
            </ardaMoneySlots.Alert>
          ) : null}
          {verificationRead.isLoading ? (
            <p role="status">Loading your verification.</p>
          ) : (
            <IdentityVerification
              verification={verification}
              checkedAt={read?.checkedAt}
              vendorUnavailable={providerNotConnected}
              existingAccountAvailable={eligibility.data?.available === true}
              busy={
                verificationRead.isFetching ||
                beginKyc.isPending ||
                beginHandoff.isPending
              }
              onStart={() => {
                setKycNotice(null);
                beginKyc.mutate({ expectedSubject });
              }}
              onRefresh={() => {
                void verificationRead.refetch();
              }}
              onExistingAccount={() => {
                setHandoffNotice(null);
                beginHandoff.mutate({ expectedSubject });
              }}
            />
          )}
        </div>
      ) : null}
      {account.account || account.gate === "revoked" ? (
        <ArdaConsentStatus />
      ) : null}
    </>
  );
}

export function SellUnitsScreen() {
  return <WithdrawScreen salesOnly />;
}
