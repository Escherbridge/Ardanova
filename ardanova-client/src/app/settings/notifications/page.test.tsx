// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

const getStatusMock = vi.fn(() => ({
  emailConfigured: false,
  pushConfigured: false,
  pushPublicKey: null,
}));

vi.mock("~/server/notifications/resend-email", () => ({
  getNotificationChannelStatus: () => getStatusMock(),
}));

import NotificationsSettingsPage from "./page";

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  vi.clearAllMocks();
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
});
