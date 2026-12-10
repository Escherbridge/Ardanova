// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { RealtimeClient } from "./realtime-client";

class MockEventSource {
  static readonly CONNECTING = 0;
  static readonly OPEN = 1;
  static readonly CLOSED = 2;
  static instances: MockEventSource[] = [];

  readonly url: string;
  readyState = MockEventSource.CONNECTING;
  onopen: ((ev: Event) => void) | null = null;
  onerror: ((ev: Event) => void) | null = null;
  onmessage: ((ev: MessageEvent<string>) => void) | null = null;
  private listeners = new Map<string, Set<EventListener>>();

  constructor(url: string) {
    this.url = url;
    MockEventSource.instances.push(this);
  }

  addEventListener(type: string, listener: EventListener): void {
    if (!this.listeners.has(type)) {
      this.listeners.set(type, new Set());
    }
    this.listeners.get(type)?.add(listener);
  }

  close(): void {
    this.readyState = MockEventSource.CLOSED;
  }

  emit(type: string, event = new Event(type)): void {
    for (const listener of this.listeners.get(type) ?? []) {
      listener(event);
    }
    if (type === "open") {
      this.readyState = MockEventSource.OPEN;
      this.onopen?.(event);
    } else if (type === "error") {
      this.onerror?.(event);
    }
  }
}

describe("RealtimeClient", () => {
  beforeEach(() => {
    MockEventSource.instances = [];
    vi.useFakeTimers();
    vi.stubGlobal("EventSource", MockEventSource);
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it("opens one /api/realtime stream and ignores duplicate connect calls while active", () => {
    const client = new RealtimeClient();
    client.connect();
    client.connect();

    expect(MockEventSource.instances).toHaveLength(1);
    const source = MockEventSource.instances[0];
    expect(source?.url).toBe("/api/realtime");

    source?.emit("open");
    client.connect();
    expect(MockEventSource.instances).toHaveLength(1);
    expect(client.getConnectionState()).toBe("connected");
  });

  it("handles realtime.error and transport errors without duplicate console.error noise and reconnects", () => {
    const errorSpy = vi
      .spyOn(console, "error")
      .mockImplementation(() => undefined);
    const client = new RealtimeClient();
    client.connect();

    const first = MockEventSource.instances[0];
    expect(first).toBeDefined();

    // Server emits realtime.error and closes the stream.
    first?.emit("realtime.error");
    expect(first?.readyState).toBe(MockEventSource.CLOSED);
    expect(client.getConnectionState()).toBe("reconnecting");
    expect(errorSpy).not.toHaveBeenCalled();

    // Fast-forward exponential backoff (1s) -> opens a fresh EventSource.
    vi.advanceTimersByTime(1000);
    expect(MockEventSource.instances).toHaveLength(2);
    expect(errorSpy).not.toHaveBeenCalled();
  });

  it("suppresses error transitions and clears reconnect timers on disconnect", () => {
    const client = new RealtimeClient();
    client.connect();

    const first = MockEventSource.instances[0];
    first?.emit("realtime.error");
    expect(client.getConnectionState()).toBe("reconnecting");

    client.disconnect();
    first?.emit("error");
    expect(client.getConnectionState()).toBe("disconnected");

    vi.advanceTimersByTime(30000);
    expect(MockEventSource.instances).toHaveLength(1);
  });
});
