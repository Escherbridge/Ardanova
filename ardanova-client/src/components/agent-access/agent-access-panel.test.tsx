// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

if (typeof globalThis.ResizeObserver === "undefined") {
  globalThis.ResizeObserver = class ResizeObserver {
    observe() {
      return undefined;
    }
    unobserve() {
      return undefined;
    }
    disconnect() {
      return undefined;
    }
  };
}

const state = vi.hoisted(() => ({
  items: [] as Array<{
    id: string;
    label: string;
    tokenPrefix: string;
    scopes: string[];
    expiresAt: string;
    lastUsedAt: string | null;
    revokedAt: string | null;
    createdAt: string;
  }>,
  invalidate: vi.fn(async () => Promise.resolve()),
}));

vi.mock("~/trpc/react", () => ({
  api: {
    useUtils: () => ({
      agentAccess: {
        list: { invalidate: state.invalidate },
      },
    }),
    agentAccess: {
      list: {
        useQuery: () => ({
          data: { items: state.items },
          isLoading: false,
          error: null,
          refetch: vi.fn(),
        }),
      },
      mint: {
        useMutation: (opts: {
          onSuccess?: (res: {
            token: { id: string };
            rawToken: string;
          }) => Promise<void> | void;
        }) => {
          const runMint = async (input: {
            label: string;
            scopes: string[];
          }) => {
            const created = {
              id: "tok-new",
              label: input.label,
              tokenPrefix: "ard_agent_abcd",
              scopes: input.scopes,
              expiresAt: "2027-01-10T00:00:00Z",
              lastUsedAt: null,
              revokedAt: null,
              createdAt: "2026-12-11T16:00:00Z",
            };
            state.items = [created];
            const payload = {
              token: created,
              rawToken: "ard_agent_secret_value_once",
            };
            await opts?.onSuccess?.(payload);
            return payload;
          };
          return {
            isPending: false,
            mutate: vi.fn((input: { label: string; scopes: string[] }) => {
              void runMint(input);
            }),
            mutateAsync: vi.fn(runMint),
          };
        },
      },
      revoke: {
        useMutation: (opts: {
          onSuccess?: (
            res: unknown,
            vars: { id: string },
          ) => Promise<void> | void;
        }) => {
          const runRevoke = async (
            vars: { id: string },
            callOpts?: { onSettled?: () => void },
          ) => {
            try {
              state.items = state.items.map((t) =>
                t.id === vars.id
                  ? { ...t, revokedAt: "2026-12-11T16:05:00Z" }
                  : t,
              );
              await opts?.onSuccess?.({ revoked: true, id: vars.id }, vars);
              return { revoked: true, id: vars.id };
            } finally {
              callOpts?.onSettled?.();
            }
          };
          return {
            isPending: false,
            mutate: vi.fn(
              (vars: { id: string }, callOpts?: { onSettled?: () => void }) => {
                void runRevoke(vars, callOpts);
              },
            ),
            mutateAsync: vi.fn((vars: { id: string }) => runRevoke(vars)),
          };
        },
      },
    },
  },
}));

import { AgentAccessPanel } from "./agent-access-panel";

afterEach(() => {
  state.items = [];
  vi.clearAllMocks();
  cleanup();
});

describe("AgentAccessPanel", () => {
  it("mints a scoped token, displays raw secret once, and confirms revocation", async () => {
    render(<AgentAccessPanel />);

    fireEvent.change(screen.getByLabelText("Label *"), {
      target: { value: "Claude Assistant" },
    });
    fireEvent.click(
      screen.getByRole("button", { name: "Create agent credential" }),
    );

    await screen.findByText("ard_agent_secret_value_once");
    await screen.findByText("Claude Assistant");

    fireEvent.click(screen.getByRole("button", { name: "Dismiss" }));
    expect(screen.queryByText("ard_agent_secret_value_once")).toBeNull();

    fireEvent.click(screen.getByRole("button", { name: "Revoke" }));
    await screen.findByText("Revoke agent credential Claude Assistant?");
    fireEvent.click(screen.getByRole("button", { name: "Revoke credential" }));

    await screen.findByText("Revoked");
  });
});
