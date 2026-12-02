// @vitest-environment jsdom
import { cleanup, fireEvent, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { FieldNoteComposer } from "./field-note-composer";
import { renderWithTrpcEdge } from "./trpc-test-edge";

/** An XHR that succeeds and reports progress, so the real upload hook runs end to end. */
class FakeXhr {
  status = 200;
  upload: { onprogress?: (event: unknown) => void } = {};
  onload?: () => void;
  onerror?: () => void;
  open() {
    /* nothing to open */
  }
  setRequestHeader() {
    /* headers are not inspected */
  }
  send() {
    this.upload.onprogress?.({ lengthComputable: true, loaded: 1, total: 2 });
    setTimeout(() => this.onload?.(), 0);
  }
}

beforeEach(() => {
  vi.stubGlobal("XMLHttpRequest", FakeXhr);
  URL.createObjectURL = () => "blob:preview";
  URL.revokeObjectURL = () => undefined;
});
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

const handlers = (publishCalls: unknown[], uploadCalls: unknown[]) => ({
  "project.getMyMemberships": () => [],
  "guild.getMyMemberships": () => [],
  "attachment.getUploadUrl": (input: unknown) => {
    uploadCalls.push(input);
    return {
      uploadUrl: "https://bucket.example/put",
      bucketPath: "posts/user_ada/20261202/barn.png",
      publicUrl: "",
      expiresAt: "2026-12-02T10:00:00Z",
    };
  },
  "feed.publish": (input: unknown) => {
    publishCalls.push(input);
    return {
      cardId: "card-1",
      outcome: "Created",
      subjectKind: "NOTE",
      subjectId: null,
      audience: "PUBLIC",
    };
  },
});

describe("posting an update with a picture", () => {
  it("uploads for the post purpose, then publishes the key with its description", async () => {
    const publishCalls: unknown[] = [];
    const uploadCalls: unknown[] = [];
    renderWithTrpcEdge(
      <FieldNoteComposer author={{ id: "ada", name: "Ada", image: null }} />,
      handlers(publishCalls, uploadCalls),
    );

    fireEvent.click(screen.getByRole("button", { name: "Post an update" }));
    fireEvent.change(screen.getByRole("textbox", { name: "Your update" }), {
      target: { value: "Roof is on" },
    });

    const file = new File(["x"], "barn.png", { type: "image/png" });
    const picker =
      document.querySelector<HTMLInputElement>('input[type="file"]')!;
    fireEvent.change(picker, { target: { files: [file] } });

    const alt = await screen.findByRole("textbox", {
      name: "Description of barn.png",
    });
    fireEvent.change(alt, { target: { value: "The new roof" } });
    fireEvent.click(screen.getByRole("button", { name: "Post update" }));

    await waitFor(() => expect(publishCalls).toHaveLength(1));
    expect(uploadCalls).toEqual([
      {
        fileName: "barn.png",
        contentType: "image/png",
        fileSize: 1,
        purpose: "post",
      },
    ]);
    expect(publishCalls[0]).toMatchObject({
      content: "Roof is on",
      media: [
        { bucketPath: "posts/user_ada/20261202/barn.png", alt: "The new roof" },
      ],
    });
  });

  it("refuses a file the post purpose does not take, right at the picker", async () => {
    renderWithTrpcEdge(
      <FieldNoteComposer author={{ id: "ada", name: "Ada", image: null }} />,
      handlers([], []),
    );
    fireEvent.click(screen.getByRole("button", { name: "Post an update" }));
    const picker =
      document.querySelector<HTMLInputElement>('input[type="file"]')!;
    fireEvent.change(picker, {
      target: {
        files: [new File(["x"], "plan.pdf", { type: "application/pdf" })],
      },
    });
    expect((await screen.findByRole("alert")).textContent).toContain(
      "plan.pdf",
    );
  });
});
