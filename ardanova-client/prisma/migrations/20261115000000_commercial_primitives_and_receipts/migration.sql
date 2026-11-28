SET lock_timeout = '5s';

-- Commercial Primitives, Ownership Receipts & Account Documents (Track: commercial-primitives-identomat-access-links_20261115)

CREATE TABLE IF NOT EXISTS "CommercialInvoice" (
    "id" TEXT NOT NULL,
    "userId" TEXT NOT NULL,
    "projectId" TEXT,
    "invoiceNumber" TEXT NOT NULL,
    "title" TEXT NOT NULL,
    "currencyCode" TEXT NOT NULL DEFAULT 'USD',
    "subtotalMinorUnits" BIGINT NOT NULL,
    "feeMinorUnits" BIGINT NOT NULL,
    "totalMinorUnits" BIGINT NOT NULL,
    "status" TEXT NOT NULL DEFAULT 'open',
    "dueAt" TIMESTAMP(3),
    "signedPaymentLink" TEXT,
    "lineItemsJson" TEXT NOT NULL,
    "createdAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,
    "paidAt" TIMESTAMP(3),
    "voidedAt" TIMESTAMP(3),

    CONSTRAINT "CommercialInvoice_pkey" PRIMARY KEY ("id")
);

CREATE UNIQUE INDEX IF NOT EXISTS "CommercialInvoice_invoiceNumber_key" ON "CommercialInvoice"("invoiceNumber");
CREATE INDEX IF NOT EXISTS "CommercialInvoice_userId_idx" ON "CommercialInvoice"("userId");
CREATE INDEX IF NOT EXISTS "CommercialInvoice_projectId_idx" ON "CommercialInvoice"("projectId");
CREATE INDEX IF NOT EXISTS "CommercialInvoice_userId_status_idx" ON "CommercialInvoice"("userId", "status");
CREATE INDEX IF NOT EXISTS "CommercialInvoice_createdAt_idx" ON "CommercialInvoice"("createdAt");

CREATE TABLE IF NOT EXISTS "OwnershipReceiptRecord" (
    "id" TEXT NOT NULL,
    "userId" TEXT NOT NULL,
    "projectId" TEXT,
    "projectTokenConfigId" TEXT,
    "holderClass" TEXT NOT NULL DEFAULT 'MEMBER',
    "receiptNumber" TEXT NOT NULL,
    "allocationOrSaleId" TEXT NOT NULL,
    "unitsAmount" TEXT NOT NULL,
    "fiatMinorUnits" BIGINT NOT NULL,
    "currencyCode" TEXT NOT NULL DEFAULT 'USD',
    "contentHash" TEXT NOT NULL,
    "azoaReceiptId" TEXT,
    "verificationStatus" TEXT NOT NULL DEFAULT 'recorded_pending_chain',
    "issuedAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT "OwnershipReceiptRecord_pkey" PRIMARY KEY ("id")
);

CREATE UNIQUE INDEX IF NOT EXISTS "OwnershipReceiptRecord_receiptNumber_key" ON "OwnershipReceiptRecord"("receiptNumber");
CREATE INDEX IF NOT EXISTS "OwnershipReceiptRecord_userId_idx" ON "OwnershipReceiptRecord"("userId");
CREATE INDEX IF NOT EXISTS "OwnershipReceiptRecord_projectId_idx" ON "OwnershipReceiptRecord"("projectId");
CREATE INDEX IF NOT EXISTS "OwnershipReceiptRecord_allocationOrSaleId_idx" ON "OwnershipReceiptRecord"("allocationOrSaleId");
CREATE INDEX IF NOT EXISTS "OwnershipReceiptRecord_issuedAt_idx" ON "OwnershipReceiptRecord"("issuedAt");

CREATE TABLE IF NOT EXISTS "AccountDocumentRecord" (
    "id" TEXT NOT NULL,
    "userId" TEXT NOT NULL,
    "documentType" TEXT NOT NULL,
    "title" TEXT NOT NULL,
    "periodStart" TIMESTAMP(3),
    "periodEnd" TIMESTAMP(3),
    "summaryJson" TEXT NOT NULL,
    "contentHash" TEXT NOT NULL,
    "downloadUrl" TEXT,
    "generatedAt" TIMESTAMP(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT "AccountDocumentRecord_pkey" PRIMARY KEY ("id")
);

CREATE INDEX IF NOT EXISTS "AccountDocumentRecord_userId_idx" ON "AccountDocumentRecord"("userId");
CREATE INDEX IF NOT EXISTS "AccountDocumentRecord_userId_documentType_idx" ON "AccountDocumentRecord"("userId", "documentType");
CREATE INDEX IF NOT EXISTS "AccountDocumentRecord_generatedAt_idx" ON "AccountDocumentRecord"("generatedAt");
