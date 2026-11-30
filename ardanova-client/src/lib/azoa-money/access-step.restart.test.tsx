// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { useState } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  AccountAccessStep,
  HANDOFF_EXPIRY_LEEWAY_MS,
  handoffIsRestartable,
} from "./access-step";

type Handoff = {
  requestId: string;
  ownership: "custodial";
  status: "pending" | "declined";
  expiresAt: string;
  delivery: "operator_stub";
};

// The faked backend: a chain of dead handoffs that the server walks four at a time, like the real walk bound.
const backend = vi.hoisted(() => ({
  chain: [] as Handoff[],
  requests: [] as string[],
  refuseOthers: false,
  failWith: null as
    | null
    | "NOT_FOUND"
    | "TOO_MANY_REQUESTS"
    | "INTERNAL_SERVER_ERROR",
  saved: null as string | null,
}));

vi.mock("next-auth/react", () => ({
  useSession: () => ({ data: { user: { id: "ada" } } }),
}));
vi.mock("azoa-sdk/react", () => ({
  useCustodialAccount: () => ({ gate: "ready", account: {}, refresh: vi.fn() }),
  useMoneyContext: () => ({
    keyStore: {
      read: () => backend.saved,
      write: (_name: string, value: string) => {
        backend.saved = value;
      },
      remove: () => {
        backend.saved = null;
      },
    },
  }),
}));
vi.mock("~/components/ui/button", () => ({
  Button: (props: React.ButtonHTMLAttributes<HTMLButtonElement>) => (
    <button {...props} />
  ),
}));
vi.mock("~/trpc/react", () => {
  const useMutation = (
    handler: (input: { id?: string }) => Handoff,
    options: {
      onSuccess?: (value: Handoff) => void;
      onError?: (error: unknown) => void;
    },
  ) => {
    const [error, setError] = useState<Error | null>(null);
    const [pending, setPending] = useState(false);
    return {
      isPending: pending,
      error,
      reset: () => setError(null),
      mutate: (input: { id?: string }) => {
        setPending(true);
        void Promise.resolve()
          .then(() => handler(input))
          .then((value) => options.onSuccess?.(value))
          .catch((failure: Error) => {
            setError(failure);
            options.onError?.(failure);
          })
          .finally(() => setPending(false));
      },
    };
  };
  const at = (id?: string) =>
    backend.chain.findIndex((entry) => entry.requestId === id);
  return {
    api: {
      money: {
        createHandoff: {
          useMutation: (options: never) =>
            useMutation(() => {
              backend.requests.push("begin");
              return backend.chain[Math.min(3, backend.chain.length - 1)];
            }, options),
        },
        resendHandoff: {
          useMutation: (options: never) =>
            useMutation((input) => {
              backend.requests.push(`resend:${input.id}`);
              if (backend.failWith)
                throw Object.assign(new Error("Refused."), {
                  data: { code: backend.failWith },
                });
              return backend.chain[
                Math.min(at(input.id) + 4, backend.chain.length - 1)
              ];
            }, options),
        },
        handoffEligibility: {
          useQuery: () => ({ data: undefined, isPending: false }),
        },
        mintAccessLink: {
          useMutation: () => ({
            mutate: vi.fn(),
            isPending: false,
            error: null,
          }),
        },
        getHandoff: {
          useQuery: ({ id }: { id: string }) => ({
            data: backend.chain[at(id)],
            error: null,
            isFetching: false,
            refetch: vi.fn(),
          }),
        },
      },
    },
  };
});

const hoursFromNow = (hours: number) =>
  new Date(Date.now() + hours * 3_600_000).toISOString();

function chainOf(deadCount: number): Handoff[] {
  const dead = Array.from({ length: deadCount }, (_, index) => ({
    requestId: `dead-${index + 1}`,
    ownership: "custodial" as const,
    status: "pending" as const,
    expiresAt: hoursFromNow(-100 + index),
    delivery: "operator_stub" as const,
  }));
  return [
    ...dead,
    {
      requestId: "fresh",
      ownership: "custodial",
      status: "pending",
      expiresAt: hoursFromNow(48),
      delivery: "operator_stub",
    },
  ];
}

beforeEach(() => {
  backend.chain = [];
  backend.requests = [];
  backend.refuseOthers = false;
  backend.failWith = null;
  backend.saved = null;
});
afterEach(cleanup);

describe("handoffIsRestartable", () => {
  const now = Date.parse("2026-11-30T12:00:00Z");
  it("waits out the server leeway before calling a pending handoff dead", () => {
    const expiresAt = new Date(now - 60_000).toISOString();
    expect(handoffIsRestartable({ status: "pending", expiresAt }, now)).toBe(
      false,
    );
    expect(
      handoffIsRestartable(
        { status: "pending", expiresAt },
        now + HANDOFF_EXPIRY_LEEWAY_MS,
      ),
    ).toBe(true);
    expect(handoffIsRestartable({ status: "declined", expiresAt }, now)).toBe(
      true,
    );
  });
});

describe("AccountAccessStep restart", () => {
  it("reaches a fresh handoff from 30 dead ones in a bounded number of requests, carrying the saved id", async () => {
    backend.chain = chainOf(30);
    backend.saved = "dead-1";
    render(<AccountAccessStep payout />);
    expect(await screen.findByText(/expired/i)).toBeTruthy();

    fireEvent.click(screen.getByRole("button", { name: "Start new setup" }));
    await waitFor(() => expect(backend.requests.length).toBe(4));
    expect(backend.saved).toBe("dead-17");
    fireEvent.click(
      await screen.findByRole("button", { name: "Start new setup" }),
    );
    await waitFor(() => expect(backend.saved).toBe("fresh"));

    expect(backend.requests.length).toBeLessThanOrEqual(8);
    expect(
      backend.requests.every((request) => request.startsWith("resend:dead-")),
    ).toBe(true);
    expect(screen.queryByText(/expired/i)).toBeNull();
  });

  it("shows a finishing state, not an expired one, inside the leeway", async () => {
    backend.chain = [
      {
        requestId: "just-lapsed",
        ownership: "custodial",
        status: "pending",
        expiresAt: new Date(Date.now() - 30_000).toISOString(),
        delivery: "operator_stub",
      },
    ];
    backend.saved = "just-lapsed";
    render(<AccountAccessStep payout />);
    expect(
      await screen.findByText(/Finishing this access request/),
    ).toBeTruthy();
    expect(
      screen.getByRole("button", { name: "Request a new link" }),
    ).toHaveProperty("disabled", true);
  });

  it("drops a saved id the server refuses as not the member's, offers a bare begin, and it works", async () => {
    backend.chain = chainOf(2);
    backend.saved = "dead-1";
    backend.failWith = "NOT_FOUND";
    render(<AccountAccessStep payout />);
    fireEvent.click(
      await screen.findByRole("button", { name: "Start new setup" }),
    );
    expect(
      await screen.findByText(
        "That setup request is no longer valid. Start again.",
      ),
    ).toBeTruthy();
    expect(backend.saved).toBeNull();
    expect(backend.requests).toEqual(["resend:dead-1"]);

    fireEvent.click(
      screen.getByRole("button", { name: "Continue secure setup" }),
    );
    await waitFor(() => expect(backend.saved).not.toBeNull());
    expect(backend.requests).toEqual(["resend:dead-1", "begin"]);
  });

  it.each(["TOO_MANY_REQUESTS", "INTERNAL_SERVER_ERROR"] as const)(
    "keeps the saved id when the refusal is %s",
    async (code) => {
      backend.chain = chainOf(2);
      backend.saved = "dead-1";
      backend.failWith = code;
      render(<AccountAccessStep payout />);
      fireEvent.click(
        await screen.findByRole("button", { name: "Start new setup" }),
      );
      expect(await screen.findByRole("alert")).toBeTruthy();
      expect(backend.requests).toEqual(["resend:dead-1"]);
      expect(backend.saved).toBe("dead-1");
      expect(screen.queryByText(/no longer valid/)).toBeNull();
    },
  );
});
