import { describe, expect, it, vi } from "vitest";
import { createArdaMoneyTransport, type MoneyHost } from "./transport";

function host(overrides: Partial<MoneyHost>): MoneyHost {
  const unavailable = async () => {
    throw new Error("No answer.");
  };
  return {
    voidCashOut: unavailable,
    voidSale: unavailable,
    accountCapabilities: unavailable,
    accountStatus: unavailable,
    ensureAccount: unavailable,
    beginKyc: unavailable,
    revokeConsent: unavailable,
    checkoutCapabilities: unavailable,
    beginCheckout: unavailable,
    getCheckout: unavailable,
    voidCheckout: unavailable,
    cashOutAvailability: unavailable,
    cashOutDestination: unavailable,
    startCashOut: unavailable,
    cashOutHistory: unavailable,
    sellable: unavailable,
    quoteSale: unavailable,
    sell: unavailable,
    ...overrides,
  };
}
const payment = {
  paymentId: "payment-one",
  status: "complete",
  settlementState: "payment_received",
  resumed: true,
  amountPaidMinorUnits: 2500,
  currencyCode: "USD",
  paymentUrl: null,
  expiresAt: null,
  admissionKey: "SECRET",
  tenantId: "tenant",
};
const withdrawal = {
  id: "cash-one",
  status: "Requested",
  statusMessage: "Your request is being confirmed.",
  amountMinorUnits: 2500,
  currencyCode: "USD",
  requestedAt: "2026-11-01T12:00:00Z",
  paidAt: null,
  reversedAt: null,
};

describe("Arda money host transport", () => {
  it("maps the real add-funds JSON names and excludes all authority fields", async () => {
    const transport = createArdaMoneyTransport(
      host({ getCheckout: async () => payment }),
    );
    const answer = await transport.checkout.get("payment-one");
    expect(answer).toEqual({
      ok: true,
      value: {
        intentId: "payment-one",
        status: "complete",
        settlementState: "payment_received",
        resumed: true,
        amountPaidMinorUnits: 2500,
        currency: "USD",
        paymentUrl: null,
        expiresAt: null,
      },
    });
  });
  it("forwards required void and only accepts a literal authoritative outcome", async () => {
    const voidCheckout = vi.fn(async () => ({ outcome: "revealed", payment }));
    const transport = createArdaMoneyTransport(host({ voidCheckout }));
    expect(await transport.checkout.void("saved-key")).toMatchObject({
      ok: true,
      value: { outcome: "revealed", intent: { intentId: "payment-one" } },
    });
    expect(voidCheckout).toHaveBeenCalledWith("saved-key");
    const unknown = createArdaMoneyTransport(
      host({
        voidCheckout: async () => ({ outcome: "void", paymentId: null }),
      }),
    );
    expect(await unknown.checkout.void("saved-key")).toMatchObject({
      ok: false,
      refusal: { code: "unconfirmed" },
    });
  });
  it.each([
    { status: "unknown_status" },
    { settlementState: "unknown_settlement" },
  ])("keeps an unknown checkout lifecycle unconfirmed: %j", async (change) => {
    const transport = createArdaMoneyTransport(
      host({ getCheckout: async () => ({ ...payment, ...change }) }),
    );
    expect(await transport.checkout.get("payment-one")).toMatchObject({
      ok: false,
      refusal: { code: "unconfirmed" },
    });
  });
  it("acknowledges only a dated revocation receipt without inventing a time", async () => {
    const dated = createArdaMoneyTransport(
      host({
        revokeConsent: async () => ({
          revoked: true,
          revokedAt: "2026-11-01T12:00:00Z",
        }),
      }),
    );
    expect(await dated.account.revokeConsent()).toEqual({
      ok: true,
      value: { revokedAt: "2026-11-01T12:00:00Z" },
    });
    const alreadyAbsent = createArdaMoneyTransport(
      host({ revokeConsent: async () => ({ revoked: true, revokedAt: null }) }),
    );
    expect(await alreadyAbsent.account.revokeConsent()).toMatchObject({
      ok: false,
      refusal: { code: "unconfirmed" },
    });
  });
  it.each([
    undefined,
    null,
    {},
    { ...withdrawal, amountMinorUnits: 9007199254740992 },
  ])(
    "an ambiguous successful cash-out payload keeps the outcome unconfirmed: %j",
    async (payload) => {
      const transport = createArdaMoneyTransport(
        host({ startCashOut: async () => payload }),
      );
      expect(
        await transport.cashOut.start({
          requestKey: "same-key",
          amountMinorUnits: 2500,
        }),
      ).toMatchObject({ ok: false, refusal: { code: "unconfirmed" } });
    },
  );
  it("replays exactly the caller's saved withdrawal bytes and strips provider identifiers", async () => {
    const startCashOut = vi.fn(async () => ({
      ...withdrawal,
      connectedAccountId: "secret-provider-id",
    }));
    const transport = createArdaMoneyTransport(host({ startCashOut }));
    const request = { requestKey: "same-key", amountMinorUnits: 2500 };
    expect(await transport.cashOut.start(request)).toEqual({
      ok: true,
      value: withdrawal,
    });
    expect(startCashOut).toHaveBeenCalledWith(request);
  });
  it("never calls tenant payout-setup and never exposes its returned setup URL", async () => {
    const cashOutDestination = vi.fn(async () => ({
      available: true,
      opened: true,
      readyToReceive: false,
      detailsSubmitted: false,
      outstandingRequirementCount: 1,
      setupUrl: "https://connect.stripe.com/secret",
      setupUrlExpiresAt: null,
      statusMessage: "Finish payout setup in AZOA.",
    }));
    const transport = createArdaMoneyTransport(host({ cashOutDestination }));
    expect(await transport.cashOut.beginDestinationSetup()).toMatchObject({
      ok: false,
      refusal: { code: "account_holder_required" },
    });
    expect(cashOutDestination).not.toHaveBeenCalled();
    expect(await transport.cashOut.destination()).toMatchObject({
      ok: true,
      value: { setupUrl: null },
    });
  });
  it("shows a reduced partner status as-is: rail off stays unavailable, not ready stays not ready", async () => {
    const answers = [
      {
        available: false,
        opened: true,
        readyToReceive: false,
        statusMessage: "Paused.",
      },
      {
        available: true,
        opened: true,
        readyToReceive: true,
        statusMessage: "Ready.",
      },
    ];
    for (const answer of answers) {
      const transport = createArdaMoneyTransport(
        host({ cashOutDestination: async () => answer }),
      );
      expect(await transport.cashOut.destination()).toMatchObject({
        ok: true,
        value: {
          available: answer.available,
          readyToReceive: answer.readyToReceive,
          accountOpened: true,
          outstandingRequirementCount: 0,
        },
      });
    }
  });
  it("keeps a thrown access refusal separate from proof of a money outcome", async () => {
    const transport = createArdaMoneyTransport(
      host({
        startCashOut: async () => {
          throw Object.assign(new Error("Permission withdrawn."), {
            data: { moneyCode: "consent_revoked" },
          });
        },
      }),
    );
    expect(
      await transport.cashOut.start({
        requestKey: "old-key",
        amountMinorUnits: 2500,
      }),
    ).toMatchObject({ ok: false, refusal: { code: "consent_revoked" } });
  });
  it.each(["refused", "counsel_approval_required"])(
    "a %s cash-out refusal keeps the saved key: it reaches the SDK as unconfirmed with its own text",
    async (moneyCode) => {
      const transport = createArdaMoneyTransport(
        host({
          startCashOut: async () => {
            throw Object.assign(new Error("AZOA refused this request."), {
              data: { moneyCode },
            });
          },
        }),
      );
      const answer = await transport.cashOut.start({
        requestKey: "kept-key",
        amountMinorUnits: 2500,
      });
      expect(answer).toMatchObject({
        ok: false,
        refusal: { code: "unconfirmed" },
      });
      expect(answer.ok === false && answer.refusal.message).not.toMatch(
        /nothing was sent|did not happen/i,
      );
    },
  );
  it.each([
    [
      "definite",
      "You already have a cash-out in progress. Wait for it to finish before starting another.",
      "You already have a cash-out in progress. Wait for it to finish before starting another.",
    ],
    [
      "needs_review",
      "We could not confirm whether this cash-out was sent. Support has been notified and must resolve it; please do not start another.",
      "We could not confirm whether this cash-out was sent. Support has been notified and must resolve it; please do not start another.",
    ],
    [
      "definite",
      "Request to /api/Payouts/withdraw failed",
      "This request could not continue. Resume the saved request to check its outcome.",
    ],
    [
      "needs_review",
      "NEEDS_REVIEW: Support must resolve it.",
      "Support must resolve it.",
    ],
  ])(
    "a typed %s cash-out refusal says its own plain sentence, never a path (%s)",
    async (moneyCode, serverText, expected) => {
      const transport = createArdaMoneyTransport(
        host({
          startCashOut: async () => {
            throw Object.assign(new Error(serverText), { data: { moneyCode } });
          },
        }),
      );
      const answer = await transport.cashOut.start({
        requestKey: "k",
        amountMinorUnits: 2500,
      });
      expect(answer).toMatchObject({
        ok: false,
        refusal: { code: moneyCode, message: expected },
      });
    },
  );
  it.each([
    [
      "404 with the BFF's unconfirmed code",
      { data: { moneyCode: "unconfirmed" } },
    ],
    ["a timeout with no money code", {}],
  ])(
    "an unanswered status read (%s) is 'unavailable, try again', never 'not known whether this went through'",
    async (_label, data) => {
      const transport = createArdaMoneyTransport(
        host({
          accountStatus: async () => {
            throw Object.assign(
              new Error("We could not confirm the result."),
              data,
            );
          },
        }),
      );
      const answer = await transport.account.status();
      expect(answer).toMatchObject({
        ok: false,
        refusal: { code: "rail_busy" },
      });
      expect(answer.ok === false && answer.refusal.code).not.toBe(
        "unconfirmed",
      );
    },
  );
  it("a value operation that goes unanswered is still unconfirmed", async () => {
    const transport = createArdaMoneyTransport(
      host({
        startCashOut: async () => {
          throw new Error("timeout");
        },
      }),
    );
    expect(
      await transport.cashOut.start({ requestKey: "k", amountMinorUnits: 100 }),
    ).toMatchObject({ ok: false, refusal: { code: "unconfirmed" } });
  });
  it("a status read answered 'set up needed' is an ordinary not-ready account", async () => {
    const transport = createArdaMoneyTransport(
      host({
        accountStatus: async () => ({
          ownership: "custodial",
          consentExpiresAt: null,
          consent: "none",
          consentScopes: [],
          kycStatus: "Unknown",
          identityReady: false,
          kycReady: false,
          walletReady: false,
          ready: false,
        }),
      }),
    );
    expect(await transport.account.status()).toMatchObject({
      ok: true,
      value: { ready: false, kycStatus: "Unknown", unavailableReason: null },
    });
  });
  it("sends the backend's durable quote id and key without recomputing quantity or price", async () => {
    const sell = vi.fn(async () => ({
      id: "sale-one",
      status: "PENDING",
      sourceTokenAmount: 3,
      quantityBaseUnits: "3",
      ardaMinorUnits: "1234567",
      currencyCode: "ARDA",
      currencyDecimals: 2,
      requestedAt: "2026-11-01T12:00:00Z",
      failureReason: null,
    }));
    const transport = createArdaMoneyTransport(host({ sell }), {
      projectTokenConfigId: "project-config",
      holderClass: "CONTRIBUTOR",
    });
    const answer = await transport.sale!.sell({
      requestKey: "sale-key",
      quoteId: "durable-quote",
    });
    expect(sell).toHaveBeenCalledWith({
      requestKey: "sale-key",
      quoteId: "durable-quote",
    });
    expect(answer).toMatchObject({
      ok: true,
      value: {
        quantityBaseUnits: "3",
        proceedsMinorUnits: 1234567,
        currencyCode: "ARDA",
      },
    });
  });
});
