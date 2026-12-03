// @vitest-environment jsdom
import {
  cleanup,
  configure,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { httpBatchLink } from "@trpc/client";
import { fetchRequestHandler } from "@trpc/server/adapters/fetch";
import { afterEach, beforeAll, describe, expect, it, vi } from "vitest";
import superjson from "superjson";
import { AzoaMoneyProvider } from "azoa-sdk/react";
import { createKeyStore } from "azoa-sdk/money";
import {
  browserOverTheBff,
  dotNetAnswer,
  fakeDotNetApi,
  type DotNetRequest,
} from "~/server/api/dotnet-test-edge";
import { api } from "~/trpc/react";
import { createArdaMoneyTransport, type MoneyHost } from "./transport";
import { AccountAccessStep, describeStepError } from "./access-step";

vi.mock("server-only", () => ({}));
// jsdom has a window, so the real env module would refuse server variables; read the fixtures browserOverTheBff stubs.
vi.mock("~/env", () => ({
  env: new Proxy({}, { get: (_target, name) => process.env[String(name)] }),
}));
vi.mock("~/server/auth", () => ({
  auth: async () => ({
    expires: "2099-01-01T00:00:00Z",
    user: { id: "ada", role: "INDIVIDUAL" },
  }),
}));
vi.mock("next-auth/react", () => ({
  useSession: () => ({
    data: { user: { id: "ada" } },
    status: "authenticated",
  }),
}));

let bff: (request: Request) => Promise<Response>;
beforeAll(async () => {
  await browserOverTheBff(); // stubs the server env the real router needs
  const { appRouter } = await import("~/server/api/root");
  const { createTRPCContext } = await import("~/server/api/trpc");
  bff = (request) =>
    fetchRequestHandler({
      endpoint: "/api/trpc",
      req: request,
      router: appRouter,
      createContext: ({ req }) => createTRPCContext({ headers: req.headers }),
    });
});
// The real router answers over in-process HTTP; a loaded machine needs more than the 1s default.
configure({ asyncUtilTimeout: 8000 });
afterEach(() => {
  cleanup();
  localStorage.clear();
  vi.unstubAllGlobals();
});

const notReadyAccount = {
  ownership: "custodial",
  consent: "none",
  consentScopes: [],
  consentExpiresAt: null,
  ready: false,
  identityReady: false,
  kycReady: false,
  walletReady: false,
  kycStatus: "Unknown",
};
const unavailable = async () => {
  throw new Error("Unexpected operation.");
};
const host: MoneyHost = {
  accountStatus: async () => notReadyAccount,
  revokeConsent: unavailable,
  voidCashOut: unavailable,
  voidSale: unavailable,
  accountCapabilities: unavailable,
  ensureAccount: unavailable,
  beginKyc: unavailable,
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
};

let lastQueryClient: QueryClient | null = null;

/** The real step over the real BFF; `wire` can replace the browser-to-BFF response (the network edge). */
function renderStep(
  options: {
    savedReference?: string;
    wire?: (request: Request) => Response | undefined;
  } = {},
) {
  const keyStore = createKeyStore({ subject: "ada", storage: localStorage });
  if (options.savedReference)
    keyStore.write("member-handoff", options.savedReference);
  const client = api.createClient({
    links: [
      httpBatchLink({
        url: "http://localhost:3000/api/trpc",
        transformer: superjson,
        fetch: (input, init) => {
          const request = new Request(
            input as RequestInfo,
            init as RequestInit,
          );
          const fake = options.wire?.(request);
          return fake ? Promise.resolve(fake) : bff(request);
        },
      }),
    ],
  });
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  lastQueryClient = queryClient;
  render(
    <QueryClientProvider client={queryClient}>
      <api.Provider client={client} queryClient={queryClient}>
        <AzoaMoneyProvider
          subject="ada"
          keyStore={keyStore}
          transport={createArdaMoneyTransport(host)}
        >
          <AccountAccessStep payout />
        </AzoaMoneyProvider>
      </api.Provider>
    </QueryClientProvider>,
  );
  return keyStore;
}

async function pressContinue() {
  const button = await screen.findByRole("button", {
    name: "Continue secure setup",
  });
  await waitFor(() => expect(button.hasAttribute("disabled")).toBe(false));
  fireEvent.click(button);
}

/** The default node answers: the setup path is available, and every other route is the test's own. */
function withEligibility(routes: (request: DotNetRequest) => Response) {
  return fakeDotNetApi((request) =>
    request.url.endsWith("/handoff/eligibility")
      ? dotNetAnswer(200, { eligible: true, available: true })
      : routes(request),
  );
}

const handoff = {
  requestId: "request-one",
  ownership: "custodial",
  status: "pending",
  expiresAt: "2099-11-02T00:00:00Z",
  delivery: "signed_link",
};
const SETUP_LINK = "Open account verification";

describe("account setup step tells the member what happened", () => {
  it("no avatar: names the next step, links to verification, never says keep the reference", async () => {
    withEligibility(() =>
      dotNetAnswer(403, {
        error: "Verify your email address first, then finish account setup.",
        code: "setup_required",
      }),
    );
    renderStep();
    await pressContinue();
    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toContain("Verify your email address first");
    expect(alert.textContent).not.toContain("Keep the current reference");
    // The page owns the single verification link; the step only says what to do.
    expect(screen.queryByRole("link", { name: SETUP_LINK })).toBeNull();
  });

  it("today's mislabelled refusal (kyb_required) gets the same next step, not business wording", async () => {
    withEligibility(() =>
      dotNetAnswer(403, {
        error: "Business verification is required before this can continue.",
        code: "kyb_required",
      }),
    );
    renderStep();
    await pressContinue();
    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toContain("Finish account setup first");
    expect(alert.textContent).not.toMatch(/business|kyb/iu);
    expect(screen.queryByRole("link", { name: SETUP_LINK })).toBeNull();
  });

  it("handoff switch off: not available here yet, no setup link", async () => {
    withEligibility(() =>
      dotNetAnswer(403, {
        error: "Account setup is not switched on.",
        code: "payments_not_configured",
      }),
    );
    renderStep();
    await pressContinue();
    expect((await screen.findByRole("alert")).textContent).toBe(
      "Account setup isn't available here yet.",
    );
    expect(screen.queryByRole("link", { name: SETUP_LINK })).toBeNull();
  });

  it("an unanswered status read with a saved reference says check again", async () => {
    withEligibility(() => dotNetAnswer(503));
    renderStep({ savedReference: "request-one" });
    expect((await screen.findByRole("alert")).textContent).toBe(
      "Setup could not be confirmed. Keep the current reference and check again.",
    );
  });

  it("an empty 200 from the API is 'could not start', and no reference is kept", async () => {
    withEligibility(() => dotNetAnswer(200));
    const keyStore = renderStep();
    await pressContinue();
    expect((await screen.findByRole("alert")).textContent).toBe(
      "Setup could not be started. Try again in a moment.",
    );
    expect(keyStore.read("member-handoff")).toBeNull();
  });

  it.each([
    [
      "an empty 200 body from the tRPC endpoint itself",
      () => new Response(null, { status: 200 }),
    ],
    [
      "a tRPC success carrying no data",
      () =>
        new Response(JSON.stringify([{ result: { data: { json: null } } }]), {
          status: 200,
          headers: { "Content-Type": "application/json" },
        }),
    ],
  ])("%s is an error state, not a no-op", async (_name, answer) => {
    withEligibility(() => dotNetAnswer(500));
    const keyStore = renderStep({
      wire: (request) =>
        new URL(request.url).pathname.endsWith("money.createHandoff")
          ? answer()
          : undefined,
    });
    await pressContinue();
    expect((await screen.findByRole("alert")).textContent).toContain(
      "Setup could not be started",
    );
    expect(keyStore.read("member-handoff")).toBeNull();
  });

  it("a successful begin saves the reference and offers exactly the returned https link", async () => {
    withEligibility(() =>
      dotNetAnswer(200, {
        ...handoff,
        signedAccessUrl: "https://azoa.example/claim/abc?t=1",
      }),
    );
    const keyStore = renderStep();
    await pressContinue();
    const link = await screen.findByRole("link", {
      name: "Open secure link",
    });
    expect(link.getAttribute("href")).toBe(
      "https://azoa.example/claim/abc?t=1",
    );
    expect(keyStore.read("member-handoff")).toBe("request-one");
  });

  it.each(["javascript:alert(1)", "http://evil.example/x", "data:text/html,x"])(
    "never offers %s as a link",
    async (url) => {
      withEligibility(() =>
        dotNetAnswer(200, { ...handoff, signedAccessUrl: url }),
      );
      renderStep();
      await pressContinue();
      await screen.findByText(/access request is saved/iu);
      expect(
        screen.queryByRole("link", { name: "Open secure link" }),
      ).toBeNull();
    },
  );
});

describe("members who cannot begin, or are told to wait, are not left guessing", () => {
  const isCreate = (r: { method: string; url: string }) =>
    r.method === "POST" && r.url.endsWith("/custodial-account/handoff");
  const isEligibility = (r: { url: string }) =>
    r.url.endsWith("/handoff/eligibility");

  it.each([
    ["email", "Contact support to have it verified."],
    ["account", "Finish account setup first"],
  ])(
    "a member whose %s step is open sees the next step and no begin button, so no begin is spent",
    async (setupStep, sentence) => {
      const requests = fakeDotNetApi((r) =>
        isEligibility(r)
          ? dotNetAnswer(200, { eligible: false, available: true, setupStep })
          : dotNetAnswer(500),
      );
      renderStep();
      await screen.findByText(sentence, { exact: false });
      expect(screen.queryByRole("link", { name: SETUP_LINK })).toBeNull();
      expect(
        screen.queryByRole("button", { name: "Continue secure setup" }),
      ).toBeNull();
      expect(requests.filter(isCreate)).toHaveLength(0);
    },
  );

  it("an older server's refusal text (code prefix, raw path) reaches the member as a plain sentence", async () => {
    fakeDotNetApi((r) =>
      isEligibility(r)
        ? dotNetAnswer(200, { eligible: true, available: true })
        : dotNetAnswer(403, {
            error:
              "KYC_FORBIDDEN: Finish account setup at /settings/verification first, then continue here.",
            code: "setup_required",
          }),
    );
    renderStep();
    await pressContinue();
    const alert = await screen.findByRole("alert");
    expect(alert.textContent).not.toMatch(/KYC_FORBIDDEN|\/settings/u);
    expect(alert.textContent).toContain("Finish account setup first");
    expect(screen.queryByRole("link", { name: SETUP_LINK })).toBeNull();
  });

  it("a rate-limited begin says to wait about an hour and cannot be pressed again", async () => {
    const requests = fakeDotNetApi((r) =>
      isEligibility(r)
        ? dotNetAnswer(200, { eligible: true, available: true })
        : dotNetAnswer(429, { error: "Too many requests. Try again shortly." }),
    );
    renderStep();
    await pressContinue();
    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toContain("about an hour");
    expect(alert.textContent).not.toContain("moment");
    const button = screen.getByRole("button", {
      name: "Continue secure setup",
    });
    await waitFor(() => expect(button.hasAttribute("disabled")).toBe(true));
    fireEvent.click(button);
    expect(requests.filter(isCreate)).toHaveLength(1);
  });

  it("a rate-limited resend says to wait a minute and its button stays disabled", async () => {
    const requests = fakeDotNetApi((r) => {
      if (isEligibility(r))
        return dotNetAnswer(200, { eligible: true, available: true });
      if (r.method === "POST")
        return dotNetAnswer(429, {
          error: "Too many requests. Try again shortly.",
        });
      return dotNetAnswer(200, handoff);
    });
    renderStep({ savedReference: "request-one" });
    const button = await screen.findByRole("button", {
      name: "Request a new link",
    });
    await waitFor(() => expect(button.hasAttribute("disabled")).toBe(false));
    fireEvent.click(button);
    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toContain("a minute");
    await waitFor(() => expect(button.hasAttribute("disabled")).toBe(true));
    expect(requests.filter((r) => r.method === "POST")).toHaveLength(1);
  });
});

describe("describeStepError picks the line by money code", () => {
  const coded = (moneyCode: string | null, message: string) =>
    Object.assign(new Error(message), { data: { moneyCode } });
  const CONFIRM =
    "Setup could not be confirmed. Keep the current reference and check again.";
  const NOT_STARTED = "Setup could not be started. Try again in a moment.";
  const SETUP =
    "Finish account setup first: verify your email and complete your profile.";
  it.each([
    [
      "setup_required",
      "begin",
      false,
      "Server next step.",
      "Server next step.",
      true,
    ],
    ["kyb_required", "begin", false, "Business words.", SETUP, true],
    [
      "kyb_required",
      "status",
      true,
      "Business words.",
      "That could not be done right now. Your saved reference stays; check again shortly.",
      false,
    ],
    [
      "account_holder_required",
      "begin",
      false,
      "x",
      "Renew your account permission under Account setup.",
      false,
    ],
    [
      "payments_not_configured",
      "begin",
      false,
      "x",
      "Account setup isn't available here yet.",
      false,
    ],
    ["unconfirmed", "begin", true, "x", CONFIRM, false],
    ["unconfirmed", "begin", false, "x", NOT_STARTED, false],
    [null, "begin", false, "x", NOT_STARTED, false],
    [null, "status", true, "x", CONFIRM, false],
  ] as const)(
    "%s from %s (reference: %s)",
    (code, source, hasReference, serverText, expected, needsSetup) => {
      expect(
        describeStepError(coded(code, serverText), source, hasReference),
      ).toEqual({ message: expected, needsSetup });
    },
  );
});

describe("the setup path exists only where the server says it can complete", () => {
  const isEligibility = (r: { url: string }) =>
    r.url.endsWith("/handoff/eligibility");
  const isGetHandoff = (r: { method: string; url: string }) =>
    r.method === "GET" && r.url.includes("/handoff/request-one");
  // Every request the page made has been answered and rendered.
  const settled = (requests: { url: string }[]) =>
    waitFor(() => {
      expect(requests.some(isEligibility)).toBe(true);
      expect(lastQueryClient?.isFetching()).toBe(0);
    });

  it("shows nothing and never reads a saved reference when the deployment cannot deliver, leaving the reference alone", async () => {
    const requests = fakeDotNetApi((r) =>
      isEligibility(r)
        ? dotNetAnswer(200, { eligible: false, available: false })
        : dotNetAnswer(200, handoff),
    );
    const keyStore = renderStep({ savedReference: "request-one" });
    await settled(requests);
    expect(screen.queryByRole("button")).toBeNull();
    expect(requests.filter(isGetHandoff)).toHaveLength(0);
    expect(keyStore.read("member-handoff")).toBe("request-one");
  });

  it("reads and shows a saved reference when the deployment can deliver", async () => {
    const requests = withEligibility(() => dotNetAnswer(200, handoff));
    renderStep({ savedReference: "request-one" });
    await screen.findByRole("button", { name: "Request a new link" });
    expect(requests.filter(isGetHandoff).length).toBeGreaterThan(0);
  });

  it("an older server answer without the field is not an open path", async () => {
    const requests = fakeDotNetApi((r) =>
      isEligibility(r)
        ? dotNetAnswer(200, { eligible: true })
        : dotNetAnswer(200, handoff),
    );
    renderStep({ savedReference: "request-one" });
    await settled(requests);
    expect(screen.queryByRole("button")).toBeNull();
    expect(requests.filter(isGetHandoff)).toHaveLength(0);
  });

  it("a failed eligibility read says it could not check and offers a retry that works", async () => {
    let healthy = false;
    const requests = fakeDotNetApi((r) =>
      isEligibility(r)
        ? healthy
          ? dotNetAnswer(200, { eligible: true, available: true })
          : dotNetAnswer(503)
        : dotNetAnswer(200, handoff),
    );
    renderStep({ savedReference: "request-one" });
    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toContain("could not check");
    expect(requests.filter(isGetHandoff)).toHaveLength(0);

    healthy = true;
    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    await screen.findByRole("button", { name: "Request a new link" });
  });
});
