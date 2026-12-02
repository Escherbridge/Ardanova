// @vitest-environment jsdom
import {
  cleanup,
  fireEvent,
  render,
  screen,
  waitFor,
  within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";

import { DeleteObjectControl } from "./delete-object-control";

afterEach(cleanup);

const renderControl = (onDelete: () => Promise<unknown>) => {
  const onDeleted = vi.fn();
  render(
    <DeleteObjectControl
      noun="guild"
      name="Timber framers"
      consequence="Its profile and updates are removed. This cannot be undone."
      onDelete={onDelete}
      onDeleted={onDeleted}
    />,
  );
  fireEvent.click(screen.getByRole("button", { name: "Delete guild" }));
  return { onDeleted, dialog: () => screen.getByRole("dialog") };
};

const confirm = (dialog: HTMLElement) =>
  fireEvent.click(within(dialog).getByRole("button", { name: "Delete guild" }));

describe("DeleteObjectControl", () => {
  it("asks first, naming the object and the consequence, and deletes nothing until confirmed", () => {
    const onDelete = vi.fn(() => Promise.resolve());
    const { dialog } = renderControl(onDelete);

    within(dialog()).getByText("Delete Timber framers?");
    within(dialog()).getByText(/This cannot be undone/);
    expect(onDelete).not.toHaveBeenCalled();
    fireEvent.click(
      within(dialog()).getByRole("button", { name: "Keep guild" }),
    );
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(onDelete).not.toHaveBeenCalled();
  });

  it("deletes on confirm and then leaves", async () => {
    const onDelete = vi.fn(() => Promise.resolve());
    const { dialog, onDeleted } = renderControl(onDelete);

    confirm(dialog());

    await waitFor(() => expect(onDeleted).toHaveBeenCalledTimes(1));
    expect(onDelete).toHaveBeenCalledTimes(1);
  });

  it("refuses with the plain sentence from the server and stays put when the object cannot be deleted", async () => {
    const refusal = Object.assign(
      new Error(
        "This guild still has other members. Remove them before deleting the guild.",
      ),
      { data: { code: "BAD_REQUEST" } },
    );
    const { dialog, onDeleted } = renderControl(() => Promise.reject(refusal));

    confirm(dialog());

    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toContain(
      "This guild still has other members. Remove them before deleting the guild.",
    );
    expect(onDeleted).not.toHaveBeenCalled();
    expect(screen.getByRole("dialog")).toBeTruthy();
  });
});
