"use client";

import { useState } from "react";
import {
  AccessLinkRideAlongCard,
  AccountDocumentsAndReportsPanel,
  InvoiceAndPaymentRequestPanel,
  OwnershipReceiptsPanel,
} from "azoa-sdk/react";
import { api } from "~/trpc/react";
import { ardaMoneySlots } from "~/lib/azoa-money/slots";
import type { SignedAccessLink } from "~/lib/azoa-money/contracts";

/** Unified access link minting, invoicing, ownership receipts, and account reports for an authenticated member. */
export function CommercialCenter({
  expectedSubject,
}: {
  expectedSubject: string;
}) {
  const enabled = Boolean(expectedSubject);
  const [mintedLink, setMintedLink] = useState<SignedAccessLink | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);

  const invoices = api.money.invoices.useQuery(
    { expectedSubject },
    { enabled, retry: false },
  );
  const paymentRequests = api.money.paymentRequests.useQuery(
    { expectedSubject },
    { enabled, retry: false },
  );
  const ownershipReceipts = api.money.ownershipReceipts.useQuery(
    { expectedSubject },
    { enabled, retry: false },
  );
  const accountDocuments = api.money.accountDocuments.useQuery(
    { expectedSubject },
    { enabled, retry: false },
  );
  const deferrals = api.money.deferrals.useQuery(
    { expectedSubject },
    { enabled, retry: false },
  );

  const mintAccessLink = api.money.mintAccessLink.useMutation();
  const createInvoice = api.money.createInvoice.useMutation();
  const payInvoice = api.money.payInvoice.useMutation();
  const voidInvoice = api.money.voidInvoice.useMutation();
  const createPaymentRequest = api.money.createPaymentRequest.useMutation();
  const issueOwnershipReceipt = api.money.issueOwnershipReceipt.useMutation();
  const generateAccountDocument =
    api.money.generateAccountDocument.useMutation();

  if (!enabled) return null;

  const busy =
    mintAccessLink.isPending ||
    createInvoice.isPending ||
    payInvoice.isPending ||
    voidInvoice.isPending ||
    createPaymentRequest.isPending ||
    issueOwnershipReceipt.isPending ||
    generateAccountDocument.isPending;

  async function runAction(
    task: () => Promise<unknown>,
    onDone?: () => Promise<unknown>,
  ) {
    setActionError(null);
    try {
      await task();
      if (onDone) await onDone();
    } catch (error) {
      setActionError(
        error instanceof Error
          ? error.message
          : "Request could not be completed.",
      );
    }
  }

  return (
    <section
      id="commercial-center"
      aria-labelledby="commercial-center-heading"
      className="space-y-6"
    >
      <h2
        id="commercial-center-heading"
        className="font-mono text-xl font-semibold"
      >
        Access links, invoices &amp; statements
      </h2>

      {actionError ? (
        <p role="alert" className="text-destructive text-sm">
          {actionError}
        </p>
      ) : null}

      <div className="grid gap-6 lg:grid-cols-2">
        <AccessLinkRideAlongCard
          link={mintedLink}
          onMint={(input) =>
            runAction(async () => {
              const created = await mintAccessLink.mutateAsync({
                expectedSubject,
                scope: input.scope,
                targetResourceId: input.targetResourceId ?? undefined,
                returnUrl: input.returnUrl ?? undefined,
              });
              setMintedLink(created);
            })
          }
          slots={ardaMoneySlots}
          busy={busy}
        />

        <AccountDocumentsAndReportsPanel
          documents={accountDocuments.data ?? []}
          deferrals={deferrals.data ?? []}
          onGenerateDocument={(draft) =>
            runAction(
              () =>
                generateAccountDocument.mutateAsync({
                  expectedSubject,
                  documentType: draft.documentType,
                  title: draft.title,
                }),
              () => accountDocuments.refetch(),
            )
          }
          slots={ardaMoneySlots}
          busy={busy}
        />
      </div>

      <InvoiceAndPaymentRequestPanel
        invoices={invoices.data ?? []}
        paymentRequests={paymentRequests.data ?? []}
        onCreateInvoice={(draft) =>
          runAction(
            () =>
              createInvoice.mutateAsync({
                expectedSubject,
                title: draft.title,
                currencyCode: draft.currencyCode,
                feeMinorUnits: draft.feeMinorUnits,
                lineItems: [
                  {
                    description: draft.description,
                    quantity: draft.quantity,
                    unitPriceMinorUnits: draft.unitPriceMinorUnits,
                    amountMinorUnits:
                      draft.quantity * draft.unitPriceMinorUnits,
                  },
                ],
              }),
            () => invoices.refetch(),
          )
        }
        onPayInvoice={(id) =>
          runAction(
            () => payInvoice.mutateAsync({ expectedSubject, id }),
            () => invoices.refetch(),
          )
        }
        onVoidInvoice={(id) =>
          runAction(
            () => voidInvoice.mutateAsync({ expectedSubject, id }),
            () => invoices.refetch(),
          )
        }
        onCreatePaymentRequest={(draft) =>
          runAction(
            () =>
              createPaymentRequest.mutateAsync({
                expectedSubject,
                title: draft.title,
                amountMinorUnits: draft.amountMinorUnits,
                currencyCode: draft.currencyCode,
                memo: draft.memo,
              }),
            () => paymentRequests.refetch(),
          )
        }
        slots={ardaMoneySlots}
        busy={busy}
      />

      <OwnershipReceiptsPanel
        receipts={ownershipReceipts.data ?? []}
        onIssueReceipt={(draft) =>
          runAction(
            () =>
              issueOwnershipReceipt.mutateAsync({
                expectedSubject,
                allocationOrSaleId: draft.allocationOrSaleId,
                holderClass: draft.holderClass,
                assetSymbol: draft.assetSymbol,
                unitsFormatted: draft.unitsFormatted,
                fiatMinorUnits: draft.fiatMinorUnits,
                currencyCode: draft.currencyCode,
              }),
            () => ownershipReceipts.refetch(),
          )
        }
        slots={ardaMoneySlots}
        busy={busy}
      />
    </section>
  );
}
