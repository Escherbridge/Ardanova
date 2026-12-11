// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

const getStatusMock = vi.fn(() => ({
  emailConfigured: false,
  pushConfigured: false,
  pushPublicKey: null as string | null,
}));

const trpcState = vi.hoisted(() => ({
  userId: "user-1" as string | null,
  pushPublicKey: null as string | null,
  emailConfigured: false,
  pushConfigured: false,
  activePushDevices: 0,
  webhooks: [] as Array<{
    id: string;
    scopeType: string;
    scopeId: string;
    targetUrl: string;
    secretPrefix: string;
    eventTypes: string[];
    active: boolean;
    createdAt: Date;
    updatedAt: Date;
    webhookDeliveries: [];
  }>,
  registerMutateAsync: vi.fn(async () => ({ id: "sub-1" })),
  unregisterMutateAsync: vi.fn(async () => ({ revoked: 1 })),
  sendTestPushMutate: vi.fn(),
  updatePrefsMutateAsync: vi.fn(async (_input?: unknown) => ({
    emailEnabled: true,
    pushEnabled: true,
    quietStart: "22:00",
    quietEnd: "07:00",
    timezone: "UTC",
  })),
  createWebhookMutate: vi.fn(),
}));

vi.mock("~/server/notifications/resend-email", () => ({
  getNotificationChannelStatus: () => getStatusMock(),
}));

vi.mock("~/server/notifications/webhook-dispatcher", () => ({
  isWebhookCryptoConfigured: () => true,
}));

vi.mock("sonner", () => ({
  toast: { success: vi.fn(), error: vi.fn() },
}));

vi.mock("~/trpc/react", () => ({
  api: {
    useUtils: () => ({
      notification: {
        getChannelSettings: { invalidate: vi.fn() },
        listWebhooks: { invalidate: vi.fn() },
      },
    }),
    notification: {
      getChannelSettings: {
        useQuery: () => ({
          data: {
            userId: trpcState.userId,
            emailConfigured: trpcState.emailConfigured,
            pushConfigured: trpcState.pushConfigured,
            pushPublicKey: trpcState.pushPublicKey,
            webhooksSupported: true,
            activePushDevices: trpcState.activePushDevices,
            preferences: {
              emailEnabled: true,
              pushEnabled: true,
              quietStart: null,
              quietEnd: null,
              timezone: "UTC",
            },
          },
          isLoading: false,
          isError: false,
          error: null,
          refetch: vi.fn(),
        }),
      },
      registerPushSubscription: {
        useMutation: () => ({
          mutateAsync: trpcState.registerMutateAsync,
          isPending: false,
        }),
      },
      unregisterPushSubscription: {
        useMutation: () => ({
          mutateAsync: trpcState.unregisterMutateAsync,
          isPending: false,
        }),
      },
      sendTestPush: {
        useMutation: () => ({
          mutate: trpcState.sendTestPushMutate,
          isPending: false,
        }),
      },
      updatePreferences: {
        useMutation: (opts?: { onSuccess?: () => void }) => ({
          mutate: (input: unknown) => {
            void trpcState
              .updatePrefsMutateAsync(input)
              .then(() => opts?.onSuccess?.());
          },
          mutateAsync: trpcState.updatePrefsMutateAsync,
          isPending: false,
        }),
      },
      listWebhooks: {
        useQuery: () => ({
          data: trpcState.webhooks,
          isLoading: false,
          isError: false,
          error: null,
          refetch: vi.fn(),
        }),
      },
      createWebhook: {
        useMutation: (opts?: { onSuccess?: (res: unknown) => void }) => ({
          mutate: (input: unknown) => {
            trpcState.createWebhookMutate(input);
            opts?.onSuccess?.({
              webhook: {
                id: "wh-1",
                scopeType: "USER",
                scopeId: "user-1",
                targetUrl: "https://hooks.example.com/ardanova",
                secretPrefix: "whsec_test12",
                eventTypes: ["notification.created"],
                active: true,
                createdAt: new Date(),
                updatedAt: new Date(),
              },
              signingSecret: "whsec_test1234567890abcdef",
            });
          },
          isPending: false,
        }),
      },
      updateWebhook: {
        useMutation: () => ({ mutate: vi.fn(), isPending: false }),
      },
      rotateWebhookSecret: {
        useMutation: () => ({ mutate: vi.fn(), isPending: false }),
      },
      deleteWebhook: {
        useMutation: () => ({ mutate: vi.fn(), isPending: false }),
      },
      sendTestWebhook: {
        useMutation: () => ({ mutate: vi.fn(), isPending: false }),
      },
      retryWebhookDelivery: {
        useMutation: () => ({ mutate: vi.fn(), isPending: false }),
      },
    },
  },
}));

import NotificationsSettingsPage from "./page";

class ResizeObserverMock {
  observe = vi.fn();
  unobserve = vi.fn();
  disconnect = vi.fn();
}

beforeEach(() => {
  vi.stubGlobal("ResizeObserver", ResizeObserverMock);
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  vi.clearAllMocks();
  trpcState.emailConfigured = false;
  trpcState.pushConfigured = false;
  trpcState.pushPublicKey = null;
  trpcState.activePushDevices = 0;
  trpcState.webhooks = [];
});

describe("notifications settings page", () => {
  it("renders title, honest unconfigured state, and no main landmark", () => {
    render(<NotificationsSettingsPage />);

    expect(
      screen.getByRole("heading", { level: 1, name: "Notifications" }),
    ).toBeDefined();
    expect(screen.queryByRole("main")).toBeNull();
    expect(screen.getByText("Pending setup")).toBeDefined();
    expect(
      screen.getByText(/Pending server setup before push delivery is active/i),
    ).toBeDefined();
    expect(screen.getByText(/Not enabled on this environment/i)).toBeDefined();
  });

  it("renders active email state and registers push alerts when configured and allowed", async () => {
    getStatusMock.mockReturnValue({
      emailConfigured: true,
      pushConfigured: true,
      pushPublicKey: null,
    });
    trpcState.emailConfigured = true;
    trpcState.pushConfigured = true;

    const requestPermission = vi
      .fn<() => Promise<NotificationPermission>>()
      .mockResolvedValue("granted");
    const register = vi.fn().mockResolvedValue({ active: {} });

    vi.stubGlobal("isSecureContext", true);
    vi.stubGlobal("PushManager", vi.fn());
    vi.stubGlobal("Notification", {
      permission: "default",
      requestPermission,
    });
    Object.defineProperty(window.navigator, "serviceWorker", {
      value: { register },
      configurable: true,
    });

    render(<NotificationsSettingsPage />);

    expect(
      screen.getByText(/Account and funding email delivery is active/i),
    ).toBeDefined();
    expect(screen.getByText("Active")).toBeDefined();

    const enableButton = await screen.findByRole("button", {
      name: "Enable alerts",
    });
    fireEvent.click(enableButton);

    await waitFor(() => {
      expect(requestPermission).toHaveBeenCalledTimes(1);
      expect(register).toHaveBeenCalledWith("/sw.js", { scope: "/" });
      expect(screen.getByRole("status").textContent).toContain(
        "Browser alert service registered on this device.",
      );
    });
  });

  it("submits outbound webhook registration and reveals one-time signing secret", async () => {
    render(<NotificationsSettingsPage />);

    const urlInput = screen.getByLabelText("Destination HTTPS URL");
    fireEvent.change(urlInput, {
      target: { value: "https://hooks.example.com/ardanova" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Add endpoint" }));

    await waitFor(() => {
      expect(trpcState.createWebhookMutate).toHaveBeenCalledWith({
        targetUrl: "https://hooks.example.com/ardanova",
        eventTypes: ["notification.created"],
        scopeType: "USER",
      });
      expect(screen.getByText(/whsec_test1234567890abcdef/)).toBeDefined();
    });
  });

  it("saves quiet hours and rolls back local push subscription when server save fails", async () => {
    const validVapidPub = Buffer.concat([
      Buffer.from([0x04]),
      Buffer.alloc(64, 1),
    ]).toString("base64url");

    getStatusMock.mockReturnValue({
      emailConfigured: true,
      pushConfigured: true,
      pushPublicKey: validVapidPub,
    });
    trpcState.pushConfigured = true;
    trpcState.pushPublicKey = validVapidPub;

    const unsubscribe = vi.fn().mockResolvedValue(true);
    const fakeSub = {
      endpoint: "https://fcm.googleapis.com/fcm/send/dev-1",
      toJSON: () => ({
        endpoint: "https://fcm.googleapis.com/fcm/send/dev-1",
        keys: {
          p256dh: validVapidPub,
          auth: Buffer.alloc(16, 2).toString("base64url"),
        },
      }),
      unsubscribe,
    };

    const pushManager = {
      getSubscription: vi.fn().mockResolvedValue(fakeSub),
      subscribe: vi.fn().mockResolvedValue(fakeSub),
    };
    const getRegistration = vi.fn().mockResolvedValue({
      active: { scriptURL: `${window.location.origin}/sw.js` },
      pushManager,
    });

    vi.stubGlobal("isSecureContext", true);
    vi.stubGlobal("PushManager", vi.fn());
    vi.stubGlobal("Notification", {
      permission: "granted",
      requestPermission: vi.fn().mockResolvedValue("granted"),
    });
    Object.defineProperty(window.navigator, "serviceWorker", {
      value: {
        register: vi.fn().mockResolvedValue({
          active: { scriptURL: `${window.location.origin}/sw.js` },
          pushManager,
        }),
        getRegistration,
      },
      configurable: true,
    });

    trpcState.registerMutateAsync.mockRejectedValueOnce(new Error("db error"));

    render(<NotificationsSettingsPage />);

    fireEvent.change(screen.getByLabelText("Start (24h)"), {
      target: { value: "22:00" },
    });
    fireEvent.change(screen.getByLabelText("End (24h)"), {
      target: { value: "07:00" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Save preferences" }));

    await waitFor(() => {
      expect(trpcState.updatePrefsMutateAsync).toHaveBeenCalledWith({
        emailEnabled: true,
        pushEnabled: true,
        quietStart: "22:00",
        quietEnd: "07:00",
        timezone: "UTC",
      });
    });

    fireEvent.click(screen.getByRole("button", { name: "Enable alerts" }));
    await waitFor(() => {
      expect(trpcState.registerMutateAsync).toHaveBeenCalledTimes(1);
      expect(unsubscribe).toHaveBeenCalled();
    });
  });
});
