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
} from "azoa-sdk/react";
import { MutationErrorNotice } from "~/components/ui/query-error-state";
import { api } from "~/trpc/react";
import { normalizeInternalReturnTo } from "~/lib/auth-navigation";
import { ArdaMoneyProvider } from "./provider";
import { AccountAccessStep } from "./access-step";
import { ArdaConsentStatus } from "./consent-status";
import { ArdaMoneyGate } from "./money-gate";
import { IdentityVerification } from "./identity-verification";
import { OpenCashOutCheck } from "./open-cash-out";
import { ardaMoneySlots } from "./slots";
import type { MoneyHolding } from "./contracts";

function PageFrame({
  title,
  children,
}: {
  title: string;
  children: ReactNode;
}) {
  return (
    <div className="mx-auto max-w-3xl space-y-6 py-6">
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
        <AccountAccessStep />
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
  return (
    <PageFrame title="Account setup">
      <ArdaMoneyProvider>
        <AccountAccessStep />
        <VerificationSteps />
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
      <ArdaMoneyProvider holding={holding}>
        <AccountAccessStep payout={!salesOnly} onApproved={refresh} />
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

function VerificationSteps() {
  const account = useCustodialAccount();
  const { data: session } = useSession();
  const expectedSubject = session?.user?.id ?? "";
  const identomat = api.money.identomatSession.useQuery(
    { expectedSubject },
    { enabled: Boolean(expectedSubject), retry: false },
  );
  const startIdentomat = api.money.startIdentomatSession.useMutation({
    onSuccess: () => {
      void identomat.refetch();
    },
  });
  // The provider is not connected when either the account or the session says so; no start action can work.
  const providerNotConnected =
    account.account?.kycStatus === "PendingVendorCredentials" ||
    identomat.data?.status === "PendingVendorCredentials";
  return (
    <>
      {account.gate === "ready" ? (
        <ardaMoneySlots.Alert tone="success">
          Your account is ready.
        </ardaMoneySlots.Alert>
      ) : account.gate === "revoked" || providerNotConnected ? null : (
        <KycStep />
      )}
      {expectedSubject ? (
        <div className="space-y-2">
          <MutationErrorNotice
            error={startIdentomat.error}
            action="start verification"
          />
          <IdentityVerification
            status={
              providerNotConnected
                ? "PendingVendorCredentials"
                : (identomat.data?.status ?? "Unknown")
            }
            session={identomat.data ?? null}
            busy={identomat.isFetching || startIdentomat.isPending}
            onStart={() => {
              startIdentomat
                .mutateAsync({ expectedSubject })
                // Exposed through startIdentomat.error
                .catch(() => undefined);
            }}
            onRefresh={() => void identomat.refetch()}
          />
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
