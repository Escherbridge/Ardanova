// G6: fixed, named, read-only queries run in the Ardanova-Client container. Prisma find* only;
// a query name selects a fixed model + column list, the handle only fills the owner filter.
import { QA_HANDLE_RULE } from "./guards.mjs";

export const ROW_QUERIES = {
  "user-link": { model: "user", where: (h) => ({ id: h }), select: { id: true, azoaAvatarId: true, isVerified: true, verificationLevel: true, role: true } },
  funding: {
    model: "fundingIntent",
    where: (h) => ({ funderUserId: h }),
    select: { id: true, status: true, platformAmountBaseUnits: true, usdReferenceMinorUnits: true, projectUnitQuantity: true, projectAssetId: true, azoaOperationId: true, settlementId: true, createdAt: true },
  },
  holdings: {
    model: "tokenBalance",
    where: (h) => ({ userId: h }),
    select: { id: true, projectTokenConfigId: true, isPlatformToken: true, balance: true, lockedBalance: true, assetId: true, walletAddress: true },
  },
  payouts: {
    model: "payoutRequest",
    where: (h) => ({ userId: h }),
    select: { id: true, status: true, sourceTokenAmount: true, ardaMinorUnits: true, usdReferenceMinorUnits: true, requestKey: true, conversionTxHash: true, payoutTxHash: true, stripePayoutId: true },
  },
  "task-escrow": {
    model: "taskEscrow",
    where: (h) => ({ funderId: h }),
    select: { id: true, taskId: true, amount: true, status: true, txHashFund: true, txHashRelease: true, txHashRefund: true },
  },
  receipts: {
    model: "ownershipReceiptRecord",
    where: (h) => ({ userId: h }),
    select: { id: true, receiptNumber: true, unitsAmount: true, fiatMinorUnits: true, azoaReceiptId: true, verificationStatus: true },
  },
};

export function assertRowsRequest(queryName, handle) {
  if (!Object.hasOwn(ROW_QUERIES, queryName)) throw new Error(`unknown rows query ${JSON.stringify(queryName)}`);
  if (!QA_HANDLE_RULE.test(handle ?? "")) throw new Error("rows: handle must match ^qa-[a-z0-9-]+$");
}

/** Container script text: runs exactly one named query for one handle; BigInt/Decimal become strings. */
export function buildRowsScript(queryName, handle) {
  assertRowsRequest(queryName, handle);
  const q = ROW_QUERIES[queryName];
  return `'use strict';
const { PrismaClient } = require('/app/node_modules/@prisma/client');
const prisma = new PrismaClient();
(async () => {
  try {
    const rows = await prisma[${JSON.stringify(q.model)}].findMany({ where: ${JSON.stringify(q.where(handle))}, select: ${JSON.stringify(q.select)}, take: 200 });
    console.log('ROWS ' + JSON.stringify(rows, (_k, v) => (typeof v === 'bigint' ? v.toString() : v)));
  } catch (e) {
    console.log('ERROR ' + String(e?.message ?? e).slice(0, 200));
    process.exitCode = 1;
  } finally {
    await prisma.$disconnect();
  }
})();
`;
}
