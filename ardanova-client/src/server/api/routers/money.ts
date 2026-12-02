import { z } from "zod";
import { apiClient } from "~/lib/api";
import type { ApiResponse } from "~/lib/api/base-client";
import { apiPath } from "~/lib/api/path";
import * as contract from "~/lib/azoa-money/contracts";
import { toSponsorSafeMessage } from "~/lib/commerce/on-ramp-status";
import { moneyRefusalError } from "~/server/api/money-refusal-error";
import { createTRPCRouter, protectedProcedure } from "~/server/api/trpc";

async function read<T>(
  call: Promise<ApiResponse<unknown>>,
  schema: z.ZodType<T>,
): Promise<T> {
  const response = await call;
  if (response.error || response.data === undefined || response.data === null) {
    throw moneyRefusalError(
      response.status >= 200 && response.status < 300
        ? { status: 502, code: "unconfirmed" }
        : { status: response.status, code: response.code },
      toSponsorSafeMessage(
        response.error,
        "We could not confirm the result. Your saved request stays available.",
      ),
    );
  }
  const value = schema.safeParse(response.data);
  if (!value.success)
    throw moneyRefusalError(
      { status: 502, code: "unconfirmed" },
      "We could not confirm the result. Your saved request stays available.",
    );
  return value.data;
}

const subjectSchema = z.object({ expectedSubject: z.string().min(1).max(128) });
const subjectProcedure = protectedProcedure
  .input(subjectSchema)
  .use(({ ctx, input, next }) => {
    if (input.expectedSubject !== ctx.session.user.id)
      throw moneyRefusalError(
        { status: 401, code: "unauthenticated" },
        "The signed-in account changed. Your saved request stays with its original account.",
      );
    return next();
  });
const idInput = z
  .object({ id: contract.recordIdSchema, ...subjectSchema.shape })
  .strict();
const keyInput = z
  .object({ requestKey: contract.requestKeySchema, ...subjectSchema.shape })
  .strict();

/** Maps a link/confirm refusal onto the closed set; anything unknown or 5xx is "unconfirmed". */
function linkRefusalOf(
  status: number,
  code: string | undefined,
): contract.LinkRefusal {
  if (status === 429) return "rate_limited";
  if (status === 401) return "unauthenticated";
  return (
    contract.LINK_REFUSALS.find((reason) => reason === code) ?? "unconfirmed"
  );
}

export const moneyRouter = createTRPCRouter({
  /** Status read with provenance (source, checkedAt, test flag) for the verification page. */
  verificationRead: subjectProcedure.query(() =>
    read(
      apiClient.azoaCustodialAccount.getStatus(),
      contract.verificationReadSchema,
    ),
  ),
  /** Finishes an existing-account link. Input is the code alone: the session is the subject, so no member id is sent. */
  confirmAzoaLink: protectedProcedure
    .input(z.object({ code: contract.linkCodeSchema }).strict())
    .mutation(async ({ input }): Promise<contract.LinkConfirmOutcome> => {
      const response = await apiClient.azoaCustodialAccount.confirmLink(
        input.code,
      );
      if (response.data) {
        return {
          outcome: "linked",
          alreadyLinked: response.data.alreadyLinked === true,
        };
      }
      return {
        outcome: "refused",
        reason:
          response.status >= 200 && response.status < 300
            ? "unconfirmed"
            : linkRefusalOf(response.status, response.code),
      };
    }),
  accountCapabilities: subjectProcedure.query(() =>
    read(
      apiClient.azoaCustodialAccount.getCapabilities(),
      contract.accountCapabilitiesSchema,
    ),
  ),
  accountStatus: subjectProcedure.query(() =>
    read(apiClient.azoaCustodialAccount.getStatus(), contract.accountSchema),
  ),
  ensureAccount: subjectProcedure.mutation(() =>
    read(apiClient.azoaCustodialAccount.ensure(), contract.accountSchema),
  ),
  beginKyc: subjectProcedure.mutation(() =>
    read(apiClient.azoaCustodialAccount.beginKyc(), contract.kycSchema),
  ),
  revokeConsent: subjectProcedure.mutation(() =>
    read(apiClient.azoaCustodialAccount.revokeConsent(), contract.revokeSchema),
  ),
  checkoutCapabilities: subjectProcedure.query(() =>
    read(
      apiClient.get("/api/add-funds/capabilities"),
      contract.backendCapabilitiesSchema.transform(
        contract.toMemberCapabilities,
      ),
    ),
  ),
  beginCheckout: subjectProcedure
    .input(contract.moneyRequestSchema.extend(subjectSchema.shape))
    .mutation(({ input }) =>
      read(
        apiClient.addFunds.begin(
          { amountMinorUnits: input.amountMinorUnits },
          input.requestKey,
        ),
        contract.checkoutSchema,
      ),
    ),
  getCheckout: subjectProcedure
    .input(idInput)
    .query(({ input }) =>
      read(apiClient.addFunds.getPayment(input.id), contract.checkoutSchema),
    ),
  voidCheckout: subjectProcedure
    .input(keyInput)
    .mutation(({ input }) =>
      read(
        apiClient.addFunds.voidRequest(input.requestKey),
        contract.checkoutVoidSchema,
      ),
    ),
  cashOutAvailability: subjectProcedure.query(() =>
    read(
      apiClient.get("/api/Payouts/withdraw/availability"),
      contract.availabilitySchema,
    ),
  ),
  cashOutDestination: subjectProcedure.query(() =>
    read(
      apiClient.get("/api/Payouts/withdraw/destination"),
      contract.destinationSchema,
    ),
  ),
  startCashOut: subjectProcedure
    .input(contract.moneyRequestSchema.extend(subjectSchema.shape))
    .mutation(({ input }) =>
      read(
        apiClient.post("/api/Payouts/withdraw", {
          requestKey: input.requestKey,
          amountMinorUnits: input.amountMinorUnits,
        }),
        contract.withdrawalSchema,
      ),
    ),
  voidCashOut: subjectProcedure
    .input(keyInput)
    .mutation(({ input }) =>
      read(
        apiClient.post(
          apiPath`/api/Payouts/withdraw/requests/${input.requestKey}/void`,
          {},
        ),
        contract.cashOutVoidSchema,
      ),
    ),
  voidSale: subjectProcedure
    .input(
      z
        .object({
          requestKey: contract.requestKeySchema,
          quoteId: contract.recordIdSchema,
          ...subjectSchema.shape,
        })
        .strict(),
    )
    .mutation(({ input }) =>
      read(
        apiClient.post(
          apiPath`/api/Payouts/sale/requests/${input.requestKey}/void`,
          { quoteId: input.quoteId },
        ),
        contract.saleVoidSchema,
      ),
    ),
  cashOutHistory: subjectProcedure.query(() =>
    read(
      apiClient.get("/api/Payouts/withdraw"),
      z.array(contract.withdrawalSchema),
    ),
  ),
  sellable: subjectProcedure.query(() =>
    read(
      apiClient.get("/api/Payouts/sellable"),
      z.array(contract.sellableSchema),
    ),
  ),
  quoteSale: subjectProcedure
    .input(
      contract.holdingSchema
        .extend({
          sourceUnitAmount: z.number().int().positive().max(2147483647),
          ...subjectSchema.shape,
        })
        .strict(),
    )
    .mutation(({ input }) =>
      read(
        apiClient.post("/api/Payouts/sale/quotes", {
          projectTokenConfigId: input.projectTokenConfigId,
          holderClass: input.holderClass,
          sourceUnitAmount: input.sourceUnitAmount,
        }),
        contract.saleQuoteSchema,
      ),
    ),
  sell: subjectProcedure
    .input(
      z
        .object({
          requestKey: contract.requestKeySchema,
          quoteId: contract.recordIdSchema,
          ...subjectSchema.shape,
        })
        .strict(),
    )
    .mutation(({ input }) =>
      read(
        apiClient.post("/api/Payouts/sale", {
          requestKey: input.requestKey,
          quoteId: input.quoteId,
        }),
        contract.saleSchema,
      ),
    ),
  getSale: subjectProcedure
    .input(idInput)
    .query(({ input }) =>
      read(
        apiClient.get(apiPath`/api/Payouts/sale/${input.id}`),
        contract.saleSchema,
      ),
    ),
  createHandoff: subjectProcedure.mutation(() =>
    read(
      apiClient.post("/api/azoa/custodial-account/handoff", {}),
      contract.handoffSchema,
    ),
  ),
  resendHandoff: subjectProcedure
    .input(idInput)
    .mutation(({ input }) =>
      read(
        apiClient.post(
          apiPath`/api/azoa/custodial-account/handoff/${input.id}/resend`,
          {},
        ),
        contract.handoffSchema,
      ),
    ),
  handoffEligibility: subjectProcedure.query(() =>
    read(
      apiClient.get("/api/azoa/custodial-account/handoff/eligibility"),
      contract.handoffEligibilitySchema,
    ),
  ),
  getHandoff: subjectProcedure
    .input(idInput)
    .query(({ input }) =>
      read(
        apiClient.get(apiPath`/api/azoa/custodial-account/handoff/${input.id}`),
        contract.handoffSchema,
      ),
    ),
  deferrals: subjectProcedure.query(() =>
    read(
      apiClient.get("/api/commercial-documents/deferrals"),
      z.array(contract.providerDeferralEntrySchema),
    ),
  ),
  mintAccessLink: subjectProcedure
    .input(
      z
        .object({
          scope: contract.accessLinkScopeSchema,
          targetResourceId: z.string().max(128).optional(),
          returnUrl: z.string().max(512).optional(),
          expiresInMinutes: z
            .number()
            .int()
            .min(1)
            .max(contract.MAX_ACCESS_LINK_EXPIRY_MINUTES)
            .optional(),
          ...subjectSchema.shape,
        })
        .strict(),
    )
    .mutation(({ input }) =>
      read(
        apiClient.post("/api/commercial-documents/access-links", {
          scope: input.scope,
          targetResourceId: input.targetResourceId,
          returnUrl: input.returnUrl,
          expiresInMinutes: input.expiresInMinutes,
        }),
        contract.signedAccessLinkSchema,
      ),
    ),
  identomatSession: subjectProcedure
    .input(
      z
        .object({
          returnUrl: z.string().max(512).optional(),
          locale: z.string().max(32).optional(),
          ...subjectSchema.shape,
        })
        .strict(),
    )
    .query(({ input }) => {
      const qs = new URLSearchParams();
      if (input.returnUrl) qs.set("returnUrl", input.returnUrl);
      if (input.locale) qs.set("locale", input.locale);
      const suffix = qs.toString();
      return read(
        apiClient.get(
          `/api/commercial-documents/identomat/session${suffix ? `?${suffix}` : ""}`,
        ),
        contract.identomatSessionStatusSchema,
      );
    }),
  startIdentomatSession: subjectProcedure
    .input(
      z
        .object({
          returnUrl: z.string().max(512).optional(),
          locale: z.string().max(32).optional(),
          ...subjectSchema.shape,
        })
        .strict(),
    )
    .mutation(({ input }) =>
      read(
        apiClient.post("/api/commercial-documents/identomat/session", {
          returnUrl: input.returnUrl,
          locale: input.locale,
        }),
        contract.identomatSessionStatusSchema,
      ),
    ),
  invoices: subjectProcedure
    .input(
      z
        .object({
          status: contract.commercialInvoiceStatusSchema.optional(),
          ...subjectSchema.shape,
        })
        .strict(),
    )
    .query(({ input }) =>
      read(
        apiClient.get(
          `/api/commercial-documents/invoices${input.status ? `?status=${encodeURIComponent(input.status)}` : ""}`,
        ),
        z.array(contract.commercialInvoiceSchema),
      ),
    ),
  createInvoice: subjectProcedure
    .input(
      z
        .object({
          title: z.string().min(1).max(200),
          projectId: z.string().max(128).optional(),
          lineItems: z.array(contract.invoiceLineItemSchema).min(1),
          dueAt: z.string().optional(),
          returnUrl: z.string().max(512).optional(),
          ...subjectSchema.shape,
        })
        .strict(),
    )
    .mutation(({ input }) =>
      read(
        apiClient.post("/api/commercial-documents/invoices", {
          title: input.title,
          projectId: input.projectId,
          lineItems: input.lineItems,
          dueAt: input.dueAt,
          returnUrl: input.returnUrl,
        }),
        contract.commercialInvoiceSchema,
      ),
    ),
  payInvoice: subjectProcedure
    .input(idInput)
    .mutation(({ input }) =>
      read(
        apiClient.post(
          apiPath`/api/commercial-documents/invoices/${input.id}/pay`,
          {},
        ),
        contract.commercialInvoiceSchema,
      ),
    ),
  voidInvoice: subjectProcedure
    .input(idInput)
    .mutation(({ input }) =>
      read(
        apiClient.post(
          apiPath`/api/commercial-documents/invoices/${input.id}/void`,
          {},
        ),
        contract.commercialInvoiceSchema,
      ),
    ),
  paymentRequests: subjectProcedure.query(() =>
    read(
      apiClient.get("/api/commercial-documents/payment-requests"),
      z.array(contract.paymentRequestRecordSchema),
    ),
  ),
  createPaymentRequest: subjectProcedure
    .input(
      z
        .object({
          title: z.string().min(1).max(200),
          amountMinorUnits: z.number().int().positive(),
          projectId: z.string().max(128).optional(),
          memo: z.string().max(500).optional(),
          dueAt: z.string().optional(),
          returnUrl: z.string().max(512).optional(),
          ...subjectSchema.shape,
        })
        .strict(),
    )
    .mutation(({ input }) =>
      read(
        apiClient.post("/api/commercial-documents/payment-requests", {
          title: input.title,
          amountMinorUnits: input.amountMinorUnits,
          projectId: input.projectId,
          memo: input.memo,
          dueAt: input.dueAt,
          returnUrl: input.returnUrl,
        }),
        contract.paymentRequestRecordSchema,
      ),
    ),
  ownershipReceipts: subjectProcedure.query(() =>
    read(
      apiClient.get("/api/commercial-documents/receipts"),
      z.array(contract.ownershipReceiptDocumentSchema),
    ),
  ),
  issueOwnershipReceipt: subjectProcedure
    .input(
      z
        .object({
          allocationOrSaleId: z.string().min(1).max(128),
          projectId: z.string().max(128).optional(),
          projectTokenConfigId: z.string().max(128).optional(),
          holderClass: z
            .enum(["CONTRIBUTOR", "INVESTOR", "FOUNDER", "MEMBER"])
            .optional(),
          assetSymbol: z.string().max(32).optional(),
          unitsFormatted: z.string().max(64).optional(),
          fiatMinorUnits: z.number().int().nonnegative().optional(),
          currencyCode: z.string().max(8).optional(),
          ...subjectSchema.shape,
        })
        .strict(),
    )
    .mutation(({ input }) =>
      read(
        apiClient.post("/api/commercial-documents/receipts", {
          allocationOrSaleId: input.allocationOrSaleId,
          projectId: input.projectId,
          projectTokenConfigId: input.projectTokenConfigId,
          holderClass: input.holderClass,
          assetSymbol: input.assetSymbol,
          unitsFormatted: input.unitsFormatted,
          fiatMinorUnits: input.fiatMinorUnits,
          currencyCode: input.currencyCode ?? "USD",
        }),
        contract.ownershipReceiptDocumentSchema,
      ),
    ),
  accountDocuments: subjectProcedure
    .input(
      z
        .object({
          documentType: contract.accountDocumentTypeSchema.optional(),
          ...subjectSchema.shape,
        })
        .strict(),
    )
    .query(({ input }) =>
      read(
        apiClient.get(
          `/api/commercial-documents/documents${input.documentType ? `?documentType=${encodeURIComponent(input.documentType)}` : ""}`,
        ),
        z.array(contract.accountDocumentReportSchema),
      ),
    ),
  generateAccountDocument: subjectProcedure
    .input(
      z
        .object({
          documentType: contract.accountDocumentTypeSchema,
          title: z.string().max(200).optional(),
          periodStart: z.string().optional(),
          periodEnd: z.string().optional(),
          ...subjectSchema.shape,
        })
        .strict(),
    )
    .mutation(({ input }) =>
      read(
        apiClient.post("/api/commercial-documents/documents", {
          documentType: input.documentType,
          title: input.title,
          periodStart: input.periodStart,
          periodEnd: input.periodEnd,
        }),
        contract.accountDocumentReportSchema,
      ),
    ),
});
