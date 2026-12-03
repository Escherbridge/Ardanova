import { z } from "zod";

const exactMinorUnits = z
  .string()
  .max(16)
  .regex(/^(?:0|[1-9]\d*)$/u)
  .refine(
    (value) => BigInt(value) <= BigInt(Number.MAX_SAFE_INTEGER),
    "Amount exceeds the supported exact display range.",
  );
const minorUnits = z.number().int().nonnegative().max(Number.MAX_SAFE_INTEGER);
export const requestKeySchema = z
  .string()
  .min(1)
  .max(128)
  .regex(/^[A-Za-z0-9._:-]+$/u);
export const recordIdSchema = z.string().min(1).max(128);
export const moneyRequestSchema = z
  .object({
    requestKey: requestKeySchema,
    amountMinorUnits: minorUnits.positive(),
  })
  .strict();
export const holdingSchema = z
  .object({
    projectTokenConfigId: recordIdSchema,
    holderClass: z.enum(["CONTRIBUTOR", "INVESTOR", "FOUNDER"]),
  })
  .strict();
export type MoneyHolding = z.infer<typeof holdingSchema>;

export const accountSchema = z.object({
  kycStatus: z.enum([
    "Unknown",
    "Pending",
    "PendingVendorCredentials",
    "Approved",
    "Rejected",
    "UnderReview",
  ]),
  identityReady: z.boolean(),
  kycReady: z.boolean(),
  walletReady: z.boolean(),
  ready: z.boolean(),
  unavailableReason: z.string().nullish(),
  reviewDueAt: z.string().nullish(),
  ownership: z.enum(["custodial", "claimed"]),
  consent: z.enum(["granted", "none"]),
  consentScopes: z.array(z.string()),
  consentExpiresAt: z.string().nullable(),
});
/** The status read with provenance, for the verification page only (the SDK keeps `accountSchema`). */
export const verificationReadSchema = accountSchema
  .pick({
    kycStatus: true,
    ready: true,
    kycReady: true,
    unavailableReason: true,
  })
  .extend({
    verificationSource: z.string().nullish(),
    verifiedAt: z.string().nullish(),
    checkedAt: z.string().nullish(),
    isTestVerification: z.boolean().nullish(),
    stale: z.boolean().nullish(),
  });
export type VerificationRead = z.infer<typeof verificationReadSchema>;
/** One-time link code the node puts on the return URL. */
export const linkCodeSchema = z.string().min(1).max(2048);
/** Refusals of `link/confirm`, reduced to a closed set so no raw code reaches the browser. */
export const LINK_REFUSALS = [
  "link_code_invalid",
  "custodial_state_present",
  "operator_not_linkable",
  "subject_already_linked",
  "account_already_linked",
  "account_not_linkable",
  "link_binding_mismatch",
  "link_refused",
  "link_expired",
  "link_busy",
  "link_unavailable",
  "setup_required",
  "unconfirmed",
  "unauthenticated",
  "rate_limited",
] as const;
export type LinkRefusal = (typeof LINK_REFUSALS)[number];
export const linkConfirmOutcomeSchema = z.discriminatedUnion("outcome", [
  z.object({ outcome: z.literal("linked"), alreadyLinked: z.boolean() }),
  z.object({ outcome: z.literal("refused"), reason: z.enum(LINK_REFUSALS) }),
]);
export type LinkConfirmOutcome = z.infer<typeof linkConfirmOutcomeSchema>;
export const accountCapabilitiesSchema = z.object({
  ready: z.boolean(),
  kycAvailable: z.boolean(),
  unavailableReason: z.string().nullish(),
});
/** Whether a begin would pass the member's own setup checks; `setupStep` names what is missing. */
export const handoffEligibilitySchema = z.object({
  eligible: z.boolean(),
  /** False when this deployment cannot deliver a handoff to the member; the page then offers no path. Absent is treated as false. */
  available: z.boolean().optional(),
  setupStep: z.enum(["email", "account"]).nullish(),
});
export const kycSchema = z.object({
  verificationUrl: z.string().nullish(),
  expiresAt: z.string().nullish(),
  instructions: z.string().nullish(),
  developmentSimulation: z.boolean(),
});
export const revokeSchema = z.object({
  revoked: z.literal(true),
  revokedAt: z.string().datetime({ offset: true }),
});
/** The money switches the browser may see: booleans only. */
export const moneySwitchesSchema = z.object({
  sponsorship: z.boolean(),
  saleBack: z.boolean(),
  onRamp: z.boolean(),
  cashOut: z.boolean(),
  accountHandoff: z.boolean(),
});
/** Why adding funds is unavailable, as a code; the member text is chosen from it, never from backend prose. */
export const unavailableCodeSchema = z.enum(["on_ramp_off", "not_ready"]);
export type UnavailableCode = z.infer<typeof unavailableCodeSchema>;
/** What the backend sends: free-text reason plus the switches (its extra fields are not forwarded). */
export const backendCapabilitiesSchema = z.object({
  available: z.boolean(),
  unavailableReason: z.string().nullish(),
  switches: moneySwitchesSchema.partial().optional(),
});
/** What the browser gets: a typed subset. New fields are optional so an older BFF still parses. */
export const capabilitiesSchema = z.object({
  available: z.boolean(),
  unavailableReason: z.string().nullable(),
  unavailableCode: unavailableCodeSchema.nullish(),
  switches: moneySwitchesSchema.partial().optional(),
});

export const ADD_FUNDS_UNAVAILABLE_TEXT: Record<UnavailableCode, string> = {
  on_ramp_off: "Adding funds isn't switched on for this site yet.",
  not_ready: "Adding funds isn't available yet.",
};

/** Backend capabilities to the member-safe view: code from switches, text from code. */
export function toMemberCapabilities(
  raw: z.infer<typeof backendCapabilitiesSchema>,
): z.infer<typeof capabilitiesSchema> {
  const unavailableCode: UnavailableCode | null = raw.available
    ? null
    : raw.switches?.onRamp === false
      ? "on_ramp_off"
      : "not_ready";
  return {
    available: raw.available,
    unavailableReason: unavailableCode
      ? ADD_FUNDS_UNAVAILABLE_TEXT[unavailableCode]
      : null,
    unavailableCode,
    switches: raw.switches ?? {},
  };
}
export const checkoutSchema = z.object({
  paymentId: recordIdSchema,
  status: z.enum([
    "starting",
    "awaiting_payment",
    "processing",
    "complete",
    "failed",
    "expired",
  ]),
  settlementState: z.enum([
    "not_started",
    "payment_received",
    "funds_applied",
    "payment_failed",
  ]),
  paymentUrl: z.string().nullish(),
  resumed: z.boolean(),
  amountPaidMinorUnits: minorUnits.nullish(),
  currencyCode: z.string().nullish(),
  expiresAt: z.string().nullish(),
});
export const checkoutVoidSchema = z.discriminatedUnion("outcome", [
  z.object({ outcome: z.literal("voided") }),
  z.object({ outcome: z.literal("revealed"), payment: checkoutSchema }),
]);
export const availabilitySchema = z.object({
  available: z.boolean(),
  destinationReady: z.boolean(),
  cashableMinorUnits: minorUnits,
  onHoldMinorUnits: minorUnits,
  availableFrom: z.string().nullable(),
  minimumAmountMinorUnits: minorUnits,
  maximumAmountMinorUnits: minorUnits,
  currencyCode: z.string().min(1),
  statusMessage: z.string(),
});
export const destinationSchema = z.object({
  available: z.boolean(),
  opened: z.boolean(),
  readyToReceive: z.boolean(),
  statusMessage: z.string(),
});
export const withdrawalSchema = z.object({
  id: recordIdSchema,
  status: z.string(),
  statusMessage: z.string(),
  amountMinorUnits: minorUnits.positive(),
  currencyCode: z.string(),
  requestedAt: z.string(),
  paidAt: z.string().nullable(),
  reversedAt: z.string().nullable(),
  // The member's own durable record of this cash-out; used by the page, never handed to the SDK.
  requestKey: z.string().nullish(),
  intentState: z.string().nullish(),
  needsReview: z.boolean().nullish(),
});
export const sellableSchema = z.object({
  projectTokenConfigId: recordIdSchema,
  projectId: recordIdSchema,
  unitName: z.string(),
  holderClass: holdingSchema.shape.holderClass.nullable(),
  sellableUnitCount: minorUnits,
  canSell: z.boolean(),
  statusMessage: z.string(),
});
export const saleQuoteSchema = z.object({
  quoteId: z.string().nullable(),
  expiresAt: z.string().nullable(),
  sourceUnitAmount: minorUnits.positive(),
  quantityBaseUnits: z
    .string()
    .max(10)
    .regex(/^[1-9]\d*$/u),
  platformMinorUnits: exactMinorUnits,
  currencyCode: z.literal("ARDA"),
  currencyDecimals: z.literal(2),
  canSell: z.boolean(),
  statusMessage: z.string(),
});
export const saleSchema = z.object({
  id: recordIdSchema,
  status: z.enum(["PENDING", "PROCESSING", "COMPLETED", "FAILED", "CANCELLED"]),
  sourceTokenAmount: minorUnits.positive(),
  quantityBaseUnits: z
    .string()
    .max(10)
    .regex(/^[1-9]\d*$/u),
  ardaMinorUnits: exactMinorUnits,
  currencyCode: z.literal("ARDA"),
  currencyDecimals: z.literal(2),
  requestedAt: z.string(),
  failureReason: z.string().nullish(),
});
export const handoffSchema = z.object({
  requestId: recordIdSchema,
  ownership: z.enum(["custodial", "claimed"]),
  status: z.enum(["pending", "approving", "approved", "declined"]),
  expiresAt: z.string(),
  delivery: z.enum(["operator_stub", "signed_link", "email", "in_app"]),
  signedAccessUrl: z.string().url().optional(),
});
export type MemberHandoff = z.infer<typeof handoffSchema>;

export const cashOutVoidSchema = z.discriminatedUnion("outcome", [
  z.object({ outcome: z.literal("voided") }),
  z.object({ outcome: z.literal("revealed"), cashOut: withdrawalSchema }),
]);
export const saleVoidSchema = z.discriminatedUnion("outcome", [
  z.object({ outcome: z.literal("voided") }),
  z.object({ outcome: z.literal("revealed"), sale: saleSchema }),
]);

// --- Commercial & Access Primitives (aligned with commercial-primitives.v1.json) ---

export const accessLinkScopeSchema = z.enum([
  "kyc",
  "consent",
  "add_funds",
  "cash_out",
  "invoice_pay",
  "receipt_view",
  "statement_view",
]);
/** Mirrors the server clamp in CommercialDocumentsService. */
export const MAX_ACCESS_LINK_EXPIRY_MINUTES = 120;

export type AccessLinkScope = z.infer<typeof accessLinkScopeSchema>;

export const signedAccessLinkSchema = z.object({
  linkId: recordIdSchema,
  externalSubject: z.string().min(1),
  scope: accessLinkScopeSchema,
  targetResourceId: z.string().nullish(),
  returnUrl: z.string().nullish(),
  signedUrl: z.string().min(1),
  signature: z.string().min(1),
  rideAlongToken: z.string().optional(),
  expiresAt: z.string().min(1),
  createdAt: z.string().optional(),
  provider: z.string().min(1),
  deferralStatus: z.enum(["active", "deferred_credentials", "sandbox_preview"]),
  deferredReason: z.string().nullish(),
});
export type SignedAccessLink = z.infer<typeof signedAccessLinkSchema>;

export const identomatSessionStatusSchema = z.object({
  provider: z.literal("Identomat"),
  status: z.enum([
    "Pending",
    "PendingVendorCredentials",
    "UnderReview",
    "Approved",
    "Rejected",
  ]),
  sessionId: z.string().nullish(),
  verificationUrl: z.string().nullish(),
  signedAccessUrl: z.string().nullish(),
  deferralLogged: z.boolean(),
  deferredReason: z.string().nullish(),
  deferralLoggedAt: z.string().nullish(),
  expiresAt: z.string().nullish(),
});
export type IdentomatSessionStatus = z.infer<
  typeof identomatSessionStatusSchema
>;

export const invoiceLineItemSchema = z.object({
  description: z.string().min(1),
  quantity: z.number().int().min(1),
  unitPriceMinorUnits: z.number().int().nonnegative(),
  amountMinorUnits: z.number().int().nonnegative(),
});
export type InvoiceLineItem = z.infer<typeof invoiceLineItemSchema>;

export const commercialInvoiceStatusSchema = z.enum([
  "draft",
  "open",
  "paid",
  "void",
  "expired",
]);
export type CommercialInvoiceStatus = z.infer<
  typeof commercialInvoiceStatusSchema
>;

export const commercialInvoiceSchema = z.object({
  id: recordIdSchema,
  invoiceNumber: z.string().min(1),
  title: z.string().optional(),
  issuerSubject: z.string().min(1),
  payerSubject: z.string().min(1),
  projectId: z.string().nullish(),
  currencyCode: z.string().min(1),
  subtotalMinorUnits: z.number().int().nonnegative(),
  feeMinorUnits: z.number().int().nonnegative(),
  totalMinorUnits: z.number().int().nonnegative(),
  tokenEquivalentUnits: z.string().nullish(),
  lineItems: z.array(invoiceLineItemSchema),
  status: commercialInvoiceStatusSchema,
  dueAt: z.string().nullish(),
  paymentLinkUrl: z.string().nullish(),
  createdAt: z.string().min(1),
  paidAt: z.string().nullish(),
  voidedAt: z.string().nullish(),
});
export type CommercialInvoice = z.infer<typeof commercialInvoiceSchema>;

export const paymentRequestRecordSchema = z.object({
  id: recordIdSchema,
  requestNumber: z.string().min(1),
  title: z.string().optional(),
  requesterSubject: z.string().min(1),
  payerSubject: z.string().min(1),
  currencyCode: z.string().min(1),
  amountMinorUnits: z.number().int().positive(),
  tokenEquivalentUnits: z.string().nullish(),
  memo: z.string().nullish(),
  status: commercialInvoiceStatusSchema,
  dueAt: z.string().nullish(),
  paymentLinkUrl: z.string().nullish(),
  createdAt: z.string().min(1),
  paidAt: z.string().nullish(),
});
export type PaymentRequestRecord = z.infer<typeof paymentRequestRecordSchema>;

export const ownershipReceiptDocumentSchema = z.object({
  receiptId: recordIdSchema,
  receiptNumber: z.string().min(1),
  allocationOrSaleId: z.string().min(1),
  holderSubject: z.string().min(1),
  holderClass: z.enum(["CONTRIBUTOR", "INVESTOR", "FOUNDER", "MEMBER"]),
  projectId: z.string().nullish(),
  projectTokenConfigId: z.string().nullish(),
  assetSymbol: z.string().min(1),
  assetResourceId: z.string().nullish(),
  unitsFormatted: z.string().min(1),
  fiatMinorUnits: z.number().int().nonnegative(),
  currencyCode: z.string().optional(),
  chainTxHash: z.string().nullish(),
  azoaReceiptId: z.string().nullish(),
  contentHash: z.string().min(1),
  issuedAt: z.string().min(1),
  verificationStatus: z.enum([
    "verified",
    "recorded_pending_chain",
    "sandbox_simulated",
  ]),
});
export type OwnershipReceiptDocument = z.infer<
  typeof ownershipReceiptDocumentSchema
>;

export const accountDocumentTypeSchema = z.enum([
  "monthly_statement",
  "payout_ledger_report",
  "ownership_certificate",
  "kyc_consent_attestation",
  "tax_activity_summary",
]);
export type AccountDocumentType = z.infer<typeof accountDocumentTypeSchema>;

export const accountDocumentReportSchema = z.object({
  documentId: recordIdSchema,
  subject: z.string().min(1),
  documentType: accountDocumentTypeSchema,
  title: z.string().min(1),
  periodStart: z.string().nullish(),
  periodEnd: z.string().nullish(),
  summaryMetrics: z.record(
    z.string(),
    z.union([z.string(), z.number(), z.boolean(), z.null()]),
  ),
  contentHash: z.string().min(1),
  downloadUrl: z.string().nullish(),
  generatedAt: z.string().min(1),
});
export type AccountDocumentReport = z.infer<typeof accountDocumentReportSchema>;

export const providerDeferralEntrySchema = z.object({
  id: recordIdSchema,
  provider: z.string().min(1),
  capability: z.string().min(1),
  reasonCode: z.string().min(1),
  message: z.string().min(1),
  missingConfigurationKeys: z.array(z.string()).optional(),
  loggedAt: z.string().min(1),
  status: z.enum(["deferred", "resolved"]),
});
export type ProviderDeferralEntry = z.infer<typeof providerDeferralEntrySchema>;
