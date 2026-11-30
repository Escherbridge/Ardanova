import fs from "node:fs";
import path from "node:path";
import { afterAll, afterEach, describe, expect, it, vi } from "vitest";
import { ACCESS_LINK_SCOPES, ACCOUNT_DOCUMENT_TYPES } from "azoa-sdk/money";
import {
  accountDocumentReportSchema,
  accountDocumentTypeSchema,
  accountSchema,
  accessLinkScopeSchema,
  commercialInvoiceSchema,
  commercialInvoiceStatusSchema,
  handoffSchema,
  identomatSessionStatusSchema,
  ownershipReceiptDocumentSchema,
  paymentRequestRecordSchema,
  providerDeferralEntrySchema,
  signedAccessLinkSchema,
} from "./contracts";
import {
  browserOverTheBff,
  dotNetAnswer,
  fakeDotNetApi,
  refusalOf,
} from "~/server/api/dotnet-test-edge";

vi.mock("server-only", () => ({}));
vi.mock("~/server/auth", () => ({
  auth: async () => ({
    expires: "2099-01-01T00:00:00Z",
    user: { id: "member-ada", role: "INDIVIDUAL" },
  }),
}));

interface JsonSchemaContract {
  $defs: {
    AccessLinkScope: { enum: string[] };
    SignedAccessLink: {
      properties: { deferralStatus: { enum: string[] } };
      required: string[];
    };
    IdentomatSessionStatus: {
      properties: { status: { enum: string[] } };
      required: string[];
    };
    CommercialInvoiceStatus: { enum: string[] };
    OwnershipReceiptDocument: {
      properties: {
        holderClass: { enum: string[] };
        verificationStatus: { enum: string[] };
      };
      required: string[];
    };
    AccountDocumentType: { enum: string[] };
    AccountDocumentReport: { required: string[] };
    ProviderDeferralEntry: {
      properties: { status: { enum: string[] } };
      required: string[];
    };
    CommercialInvoice: { required: string[] };
    PaymentRequestRecord: { required: string[] };
  };
}

// Vendored copy must equal the pinned azoa-upstream submodule; see AGENTS.md "Contract drift check".
const vendoredContractPath = path.resolve(
  __dirname,
  "commercial-primitives.v1.json",
);
const upstreamGitlinkPath = path.resolve(
  process.cwd(),
  "../contracts/azoa-upstream/contracts/commercial-primitives.v1.json",
);
const upstreamPresent = fs.existsSync(upstreamGitlinkPath);
const upstreamRequired =
  process.env.REQUIRE_AZOA_UPSTREAM === "1" || process.env.CI === "true";

function loadVendoredContract(): JsonSchemaContract {
  return JSON.parse(
    fs.readFileSync(vendoredContractPath, "utf8"),
  ) as JsonSchemaContract;
}

const sampleLink = {
  linkId: "lnk-001",
  externalSubject: "member-ada",
  scope: "kyc" as const,
  targetResourceId: null,
  returnUrl: "https://ardanova.local/portfolio",
  signedUrl: "https://azoa.local/ride/lnk-001?sig=abc",
  signature: "hmac-sha256-sig",
  expiresAt: "2026-11-16T00:00:00Z",
  createdAt: "2026-11-15T12:00:00Z",
  provider: "Identomat",
  deferralStatus: "deferred_credentials" as const,
  deferredReason: "Identomat credentials queued for deployment.",
};

const sampleIdentomatSession = {
  provider: "Identomat" as const,
  status: "PendingVendorCredentials" as const,
  sessionId: "ident-001",
  verificationUrl: null,
  signedAccessUrl: "https://azoa.local/ride/lnk-001?sig=abc",
  deferralLogged: true,
  deferredReason: "Identomat credentials queued for deployment.",
  deferralLoggedAt: "2026-11-15T12:00:00Z",
  expiresAt: "2026-11-16T00:00:00Z",
};

const sampleInvoice = {
  id: "inv-001",
  invoiceNumber: "INV-2026-001",
  title: "Q4 Equity Contribution",
  issuerSubject: "ardanova-treasury",
  payerSubject: "member-ada",
  currencyCode: "USD",
  subtotalMinorUnits: 50000,
  feeMinorUnits: 150,
  totalMinorUnits: 50150,
  tokenEquivalentUnits: "501.500000",
  lineItems: [
    {
      description: "Project allocation tranche",
      quantity: 1,
      unitPriceMinorUnits: 50000,
      amountMinorUnits: 50000,
    },
  ],
  status: "open" as const,
  dueAt: "2026-11-30T00:00:00Z",
  paymentLinkUrl: "https://azoa.local/ride/inv-001?sig=xyz",
  createdAt: "2026-11-15T12:00:00Z",
  paidAt: null,
  voidedAt: null,
};

const samplePaymentRequest = {
  id: "prq-001",
  requestNumber: "PRQ-2026-001",
  title: "Capital call request",
  requesterSubject: "ardanova-treasury",
  payerSubject: "member-ada",
  currencyCode: "USD",
  amountMinorUnits: 25000,
  tokenEquivalentUnits: null,
  memo: "Milestone 2 draw",
  status: "open" as const,
  dueAt: "2026-11-30T00:00:00Z",
  paymentLinkUrl: "https://azoa.local/ride/prq-001?sig=pqr",
  createdAt: "2026-11-15T12:00:00Z",
  paidAt: null,
};

const sampleReceipt = {
  receiptId: "rcp-001",
  receiptNumber: "RCP-2026-001",
  allocationOrSaleId: "alloc-101",
  holderSubject: "member-ada",
  holderClass: "MEMBER" as const,
  assetSymbol: "ARDA",
  assetResourceId: "asset-42",
  unitsFormatted: "125.0000",
  fiatMinorUnits: 25000,
  currencyCode: "USD",
  chainTxHash: null,
  contentHash:
    "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
  issuedAt: "2026-11-15T12:05:00Z",
  verificationStatus: "recorded_pending_chain" as const,
};

const sampleDocument = {
  documentId: "doc-001",
  subject: "member-ada",
  documentType: "monthly_statement" as const,
  title: "November 2026 Account Statement",
  periodStart: "2026-11-01T00:00:00Z",
  periodEnd: "2026-11-30T23:59:59Z",
  summaryMetrics: {
    invoiceCount: 1,
    receiptCount: 1,
    deferredProviders: 1,
    statementCurrency: "USD",
    complete: true,
    note: null,
  },
  contentHash:
    "a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2",
  downloadUrl: "https://azoa.local/ride/doc-001?sig=doc",
  generatedAt: "2026-11-15T12:10:00Z",
};

const sampleDeferral = {
  id: "def-001",
  provider: "Identomat",
  capability: "kyc_session",
  reasonCode: "missing_vendor_credentials",
  message: "Identomat API credentials are queued for this environment.",
  missingConfigurationKeys: ["Identomat:ApiKey", "Identomat:CompanyKey"],
  loggedAt: "2026-11-15T12:00:00Z",
  status: "deferred" as const,
};

describe("vendored contract matches the azoa-upstream submodule", () => {
  // Missing submodule: fail where required (CI), otherwise report skipped with the reason.
  it.runIf(upstreamRequired && !upstreamPresent)(
    "requires the submodule to be checked out",
    () => {
      expect.fail(
        `contracts/azoa-upstream is not checked out (looked for ${upstreamGitlinkPath}); run "git submodule update --init contracts/azoa-upstream" or check out with submodules: true`,
      );
    },
  );

  it.skipIf(!upstreamPresent)(
    "has no drift from the pinned upstream schema",
    () => {
      expect(
        loadVendoredContract(),
        "the vendored schema drifted from the azoa-upstream gitlink; copy it over",
      ).toEqual(JSON.parse(fs.readFileSync(upstreamGitlinkPath, "utf8")));
    },
  );
});

describe("shared commercial-primitives.v1.json contract parity", () => {
  it("keeps Zod enums aligned with the vendored schema and azoa-sdk", () => {
    const schema = loadVendoredContract();
    expect(accessLinkScopeSchema.options).toEqual(
      schema.$defs.AccessLinkScope.enum,
    );
    expect([...ACCESS_LINK_SCOPES]).toEqual(schema.$defs.AccessLinkScope.enum);
    expect(signedAccessLinkSchema.shape.deferralStatus.options).toEqual(
      schema.$defs.SignedAccessLink.properties.deferralStatus.enum,
    );
    expect(identomatSessionStatusSchema.shape.status.options).toEqual(
      schema.$defs.IdentomatSessionStatus.properties.status.enum,
    );
    expect(commercialInvoiceStatusSchema.options).toEqual(
      schema.$defs.CommercialInvoiceStatus.enum,
    );
    expect(ownershipReceiptDocumentSchema.shape.holderClass.options).toEqual(
      schema.$defs.OwnershipReceiptDocument.properties.holderClass.enum,
    );
    expect(
      ownershipReceiptDocumentSchema.shape.verificationStatus.options,
    ).toEqual(
      schema.$defs.OwnershipReceiptDocument.properties.verificationStatus.enum,
    );
    expect(accountDocumentTypeSchema.options).toEqual(
      schema.$defs.AccountDocumentType.enum,
    );
    expect([...ACCOUNT_DOCUMENT_TYPES]).toEqual(
      schema.$defs.AccountDocumentType.enum,
    );
    expect(providerDeferralEntrySchema.shape.status.options).toEqual(
      schema.$defs.ProviderDeferralEntry.properties.status.enum,
    );
    expect(accountSchema.shape.kycStatus.options).toContain(
      "PendingVendorCredentials",
    );
  });

  it("validates canonical commercial payloads and preserves optional signedAccessUrl on handoff", () => {
    expect(signedAccessLinkSchema.parse(sampleLink)).toEqual(sampleLink);
    expect(identomatSessionStatusSchema.parse(sampleIdentomatSession)).toEqual(
      sampleIdentomatSession,
    );
    expect(commercialInvoiceSchema.parse(sampleInvoice)).toEqual(sampleInvoice);
    expect(paymentRequestRecordSchema.parse(samplePaymentRequest)).toEqual(
      samplePaymentRequest,
    );
    expect(ownershipReceiptDocumentSchema.parse(sampleReceipt)).toEqual(
      sampleReceipt,
    );
    expect(accountDocumentReportSchema.parse(sampleDocument)).toEqual(
      sampleDocument,
    );
    expect(providerDeferralEntrySchema.parse(sampleDeferral)).toEqual(
      sampleDeferral,
    );

    const parsedHandoff = handoffSchema.parse({
      requestId: "req-1",
      ownership: "custodial",
      status: "pending",
      expiresAt: "2026-11-16T00:00:00Z",
      delivery: "signed_link",
      signedAccessUrl: "https://azoa.local/ride/lnk-001?sig=abc",
    });
    expect(parsedHandoff.signedAccessUrl).toBe(
      "https://azoa.local/ride/lnk-001?sig=abc",
    );
  });
});

const browser = await browserOverTheBff();

afterEach(() => {
  vi.unstubAllGlobals();
});

afterAll(() => {
  vi.unstubAllEnvs();
});

describe("moneyRouter commercial document procedures", () => {
  it("forwards mintAccessLink and binds actor signature", async () => {
    const requests = fakeDotNetApi(() => dotNetAnswer(200, sampleLink));
    const result = await browser.money.mintAccessLink.mutate({
      expectedSubject: "member-ada",
      scope: "kyc",
      returnUrl: "https://ardanova.local/portfolio",
    });
    expect(result.linkId).toBe("lnk-001");
    expect(requests[0]).toMatchObject({
      method: "POST",
      signedActor: "member-ada",
      body: {
        scope: "kyc",
        returnUrl: "https://ardanova.local/portfolio",
      },
    });
    expect(requests[0]?.url).toMatch(
      /\/api\/commercial-documents\/access-links$/u,
    );
  });

  it("queries and starts Identomat sessions with PendingVendorCredentials support", async () => {
    const requests = fakeDotNetApi(() =>
      dotNetAnswer(200, sampleIdentomatSession),
    );
    const queried = await browser.money.identomatSession.query({
      expectedSubject: "member-ada",
      locale: "en-US",
    });
    expect(queried.status).toBe("PendingVendorCredentials");
    expect(requests[0]?.method).toBe("GET");
    expect(requests[0]?.url).toMatch(
      /\/api\/commercial-documents\/identomat\/session\?locale=en-US$/u,
    );

    const started = await browser.money.startIdentomatSession.mutate({
      expectedSubject: "member-ada",
      returnUrl: "https://ardanova.local/settings/verification",
    });
    expect(started.deferralLogged).toBe(true);
    expect(requests[1]).toMatchObject({
      method: "POST",
      signedActor: "member-ada",
      body: { returnUrl: "https://ardanova.local/settings/verification" },
    });
  });

  it("forwards invoices, payment requests, receipts, documents, and deferrals", async () => {
    const requests = fakeDotNetApi((req) => {
      if (req.url.endsWith("/invoices") && req.method === "POST") {
        return dotNetAnswer(200, sampleInvoice);
      }
      if (req.url.endsWith("/invoices/inv-001/pay")) {
        return dotNetAnswer(200, { ...sampleInvoice, status: "paid" });
      }
      if (req.url.endsWith("/invoices/inv-001/void")) {
        return dotNetAnswer(200, { ...sampleInvoice, status: "void" });
      }
      if (req.url.includes("/invoices")) {
        return dotNetAnswer(200, [sampleInvoice]);
      }
      if (req.url.endsWith("/payment-requests") && req.method === "POST") {
        return dotNetAnswer(200, samplePaymentRequest);
      }
      if (req.url.endsWith("/payment-requests")) {
        return dotNetAnswer(200, [samplePaymentRequest]);
      }
      if (req.url.endsWith("/receipts") && req.method === "POST") {
        return dotNetAnswer(200, sampleReceipt);
      }
      if (req.url.endsWith("/receipts")) {
        return dotNetAnswer(200, [sampleReceipt]);
      }
      if (req.url.endsWith("/documents") && req.method === "POST") {
        return dotNetAnswer(200, sampleDocument);
      }
      if (req.url.includes("/documents")) {
        return dotNetAnswer(200, [sampleDocument]);
      }
      return dotNetAnswer(200, [sampleDeferral]);
    });

    await browser.money.createInvoice.mutate({
      expectedSubject: "member-ada",
      title: "Q4 Equity Contribution",
      lineItems: sampleInvoice.lineItems,
    });
    await browser.money.invoices.query({
      expectedSubject: "member-ada",
      status: "open",
    });
    const paid = await browser.money.payInvoice.mutate({
      expectedSubject: "member-ada",
      id: "inv-001",
    });
    expect(paid.status).toBe("paid");
    const voided = await browser.money.voidInvoice.mutate({
      expectedSubject: "member-ada",
      id: "inv-001",
    });
    expect(voided.status).toBe("void");

    await browser.money.createPaymentRequest.mutate({
      expectedSubject: "member-ada",
      title: "Capital call request",
      amountMinorUnits: 25000,
    });
    const prqs = await browser.money.paymentRequests.query({
      expectedSubject: "member-ada",
    });
    expect(prqs).toHaveLength(1);

    await browser.money.issueOwnershipReceipt.mutate({
      expectedSubject: "member-ada",
      allocationOrSaleId: "alloc-101",
      holderClass: "MEMBER",
      assetSymbol: "ARDA",
      unitsFormatted: "125.0000",
      fiatMinorUnits: 25000,
    });
    const receipts = await browser.money.ownershipReceipts.query({
      expectedSubject: "member-ada",
    });
    expect(receipts[0]?.receiptNumber).toBe("RCP-2026-001");

    await browser.money.generateAccountDocument.mutate({
      expectedSubject: "member-ada",
      documentType: "monthly_statement",
      title: "November 2026 Account Statement",
    });
    const docs = await browser.money.accountDocuments.query({
      expectedSubject: "member-ada",
      documentType: "monthly_statement",
    });
    expect(docs[0]?.documentId).toBe("doc-001");

    const deferrals = await browser.money.deferrals.query({
      expectedSubject: "member-ada",
    });
    expect(deferrals[0]?.provider).toBe("Identomat");
    expect(requests.length).toBe(11);
  });

  it("refuses an expiry beyond the server's 120-minute clamp before calling the API", async () => {
    const requests = fakeDotNetApi(() => dotNetAnswer(200, sampleLink));
    await expect(
      browser.money.mintAccessLink.mutate({
        expectedSubject: "member-ada",
        scope: "consent",
        expiresInMinutes: 121,
      }),
    ).rejects.toThrow();
    expect(requests).toEqual([]);
    await browser.money.mintAccessLink.mutate({
      expectedSubject: "member-ada",
      scope: "consent",
      expiresInMinutes: 120,
    });
    expect(requests).toHaveLength(1);
  });

  it("refuses commercial calls when expectedSubject mismatches the signed-in member", async () => {
    const requests = fakeDotNetApi(() => dotNetAnswer(200, sampleLink));
    const failure = await refusalOf(
      browser.money.mintAccessLink.mutate({
        expectedSubject: "other-member",
        scope: "kyc",
      }),
    );
    expect(failure.data?.moneyCode).toBe("unauthenticated");
    expect(requests).toEqual([]);
  });
});
