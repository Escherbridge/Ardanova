import { afterAll, afterEach, describe, expect, it, vi } from "vitest";
import {
  browserOverTheBff,
  dotNetAnswer,
  fakeDotNetApi,
} from "~/server/api/dotnet-test-edge";
vi.mock("server-only", () => ({}));
vi.mock("~/server/auth", () => ({
  auth: async () => ({
    expires: "2099-01-01T00:00:00Z",
    user: { id: "ada", role: "INDIVIDUAL" },
  }),
}));
const browser = await browserOverTheBff();
afterEach(() => vi.unstubAllGlobals());
afterAll(() => vi.unstubAllEnvs());

const switches = (onRamp: boolean) => ({
  sponsorship: true,
  saleBack: true,
  onRamp,
  cashOut: true,
  accountHandoff: true,
});

describe("add-funds capabilities say why, without internal wording", () => {
  it.each([
    [
      "on-ramp switched off",
      {
        available: false,
        unavailableReason: "Adding funds is unavailable on this deployment.",
        switches: switches(false),
      },
      "on_ramp_off",
      "Adding funds isn't switched on for this site yet.",
    ],
    [
      "switched on but the node cannot take a purchase",
      {
        available: false,
        unavailableReason: "KYB_REQUIRED: price schedule refused",
        switches: switches(true),
      },
      "not_ready",
      "Adding funds isn't available yet.",
    ],
  ])("%s", async (_name, backend, unavailableCode, unavailableReason) => {
    fakeDotNetApi(() =>
      dotNetAnswer(200, { ...backend, enforceFundingAuthorization: true }),
    );
    const view = await browser.money.checkoutCapabilities.query({
      expectedSubject: "ada",
    });
    expect(view).toEqual({
      available: false,
      unavailableCode,
      unavailableReason,
      switches: backend.switches,
    });
    expect(JSON.stringify(view)).not.toMatch(/kyb|enforceFunding/iu);
  });

  it("available passes through with its switches and no reason", async () => {
    fakeDotNetApi(() =>
      dotNetAnswer(200, {
        available: true,
        unavailableReason: null,
        switches: switches(true),
        enforceFundingAuthorization: false,
      }),
    );
    expect(
      await browser.money.checkoutCapabilities.query({
        expectedSubject: "ada",
      }),
    ).toEqual({
      available: true,
      unavailableCode: null,
      unavailableReason: null,
      switches: switches(true),
    });
  });
});
