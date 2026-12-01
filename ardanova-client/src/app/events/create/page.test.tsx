// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

import { wallTimeToInstant } from "~/lib/events/event-time";
import CreateEventPage from "./page";

const created = vi.hoisted(() => ({
  inputs: [] as { date: string; startTime: string; timezone: string }[],
}));

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: () => undefined }),
}));
vi.mock("sonner", () => ({
  toast: { success: () => undefined, error: () => undefined },
}));
// Network edge: tRPC hooks. The form, its zone picker and its submit logic run for real.
vi.mock("~/trpc/react", () => ({
  api: {
    enum: {
      getByName: {
        useQuery: () => ({
          data: ["MEETUP", "WORKSHOP"],
          isLoading: false,
          error: null,
        }),
      },
    },
    feed: {
      publish: {
        useMutation: () => ({
          mutateAsync: () => Promise.resolve({}),
          isPending: false,
        }),
      },
    },
    event: {
      create: {
        useMutation: () => ({
          mutateAsync: (input: {
            date: string;
            startTime: string;
            timezone: string;
          }) => {
            created.inputs.push(input);
            return Promise.resolve({ id: "event-1" });
          },
          isPending: false,
        }),
      },
    },
  },
}));

vi.stubGlobal(
  "ResizeObserver",
  class {
    observe = vi.fn();
    unobserve = vi.fn();
    disconnect = vi.fn();
  },
);

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  created.inputs.length = 0;
});

function browserIn(zone: string) {
  vi.spyOn(Intl.DateTimeFormat.prototype, "resolvedOptions").mockReturnValue({
    timeZone: zone,
  } as Intl.ResolvedDateTimeFormatOptions);
}

describe("create event page in the organiser's browser zone", () => {
  it.each([
    ["America/Denver", "America/Denver", "2027-03-10T17:00:00.000Z"],
    ["Asia/Tokyo", "Asia/Tokyo", "2027-03-10T01:00:00.000Z"],
    ["Europe/Berlin", "Europe/Berlin", "2027-03-10T09:00:00.000Z"],
    ["UTC", "UTC", "2027-03-10T10:00:00.000Z"],
    ["Mars/Olympus", "UTC", "2027-03-10T10:00:00.000Z"],
  ])(
    "renders, selects %s and submits 10:00 as the right instant",
    async (browser, selected, instant) => {
      browserIn(browser);
      render(<CreateEventPage />);

      const picker = await screen.findByRole("combobox", { name: "Timezone" });
      await waitFor(() =>
        expect(picker.textContent).toBe(selected.replaceAll("_", " ")),
      );

      fireEvent.change(screen.getByLabelText(/Event Title/), {
        target: { value: "Forge night" },
      });
      fireEvent.change(screen.getByLabelText(/Description/), {
        target: { value: "Bring a broken tool and a friend." },
      });
      fireEvent.change(
        document.querySelector<HTMLSelectElement>("select[aria-hidden]")!,
        { target: { value: "MEETUP" } },
      );
      fireEvent.change(screen.getByLabelText(/Date/), {
        target: { value: "2027-03-10" },
      });
      fireEvent.change(screen.getByLabelText(/Start Time/), {
        target: { value: "10:00" },
      });
      fireEvent.submit(screen.getByRole("button", { name: /create event/i }));

      await waitFor(() => expect(created.inputs).toHaveLength(1));
      const input = created.inputs[0];
      expect(input.timezone).toBe(selected);
      expect(
        wallTimeToInstant(input.date, input.startTime, input.timezone),
      ).toBe(instant);
    },
  );
});
