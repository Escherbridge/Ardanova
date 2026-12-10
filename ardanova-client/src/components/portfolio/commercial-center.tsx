"use client";

import { useState } from "react";
import {
  AccountDocumentsAndReportsPanel,
  InvoiceAndPaymentRequestPanel,
  OwnershipReceiptsPanel,
} from "azoa-sdk/react";
import { api } from "~/trpc/react";
import { describeMutationError } from "~/components/ui/query-error-copy";
import { ardaMoneySlots } from "~/lib/azoa-money/slots";
import { memberDeferralNotices } from "~/lib/azoa-money/deferral-copy";

/** Invoicing, ownership receipts, and account reports for an authenticated member. */
export function CommercialCenter({
  expectedSubject,
}: {
  expectedSubject: string;
}) {
  const enabled = Boolean(expectedSubject);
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

  const createInvoice = api.money.createInvoice.useMutation();
  const payInvoice = api.money.payInvoice.useMutation();
  const voidInvoice = api.money.voidInvoice.useMutation();
  const createPaymentRequest = api.money.createPaymentRequest.useMutation();
  const issueOwnershipReceipt = api.money.issueOwnershipReceipt.useMutation();
  const generateAccountDocument =
    api.money.generateAccountDocument.useMutation();

  if (!enabled) return null;

  const busy =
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
      setActionError(describeMutationError(error, "complete the request"));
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
        Invoices &amp; statements
      </h2>

      {actionError ? (
        <p role="alert" className="text-destructive text-sm">
          {actionError}
        </p>
      ) : null}

      {memberDeferralNotices(deferrals.data ?? []).map((notice) => (
        <ardaMoneySlots.Alert key={notice} tone="warning">
          {notice}
        </ardaMoneySlots.Alert>
      ))}

      <AccountDocumentsAndReportsPanel
        documents={accountDocuments.data ?? []}
        deferrals={[]}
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

      <InvoiceAndPaymentRequestPanel
        invoices={invoices.data ?? []}
        paymentRequests={paymentRequests.data ?? []}
        onCreateInvoice={(draft) =>
          runAction(
            () =>
              createInvoice.mutateAsync({
                expectedSubject,
                title: draft.title,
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
