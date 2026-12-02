"use client";

import { useId, useRef } from "react";
import { ImagePlus, Loader2, X } from "lucide-react";

import { Button } from "~/components/ui/button";
import { Input } from "~/components/ui/input";
import {
  MEDIA_UPLOAD_RULES,
  mediaAcceptAttribute,
  type MediaUploadPurpose,
} from "~/lib/contracts/media-upload";

import type { MediaUpload } from "./use-media-upload";

/**
 * Picker + previews for a `useMediaUpload` state: add, remove, alt text, per-file progress and
 * errors. The hook owns validation and the upload.
 */
export function MediaUploader({
  upload,
  purpose,
  label = "Add images",
  withAlt = true,
}: {
  upload: MediaUpload;
  purpose: MediaUploadPurpose;
  label?: string;
  withAlt?: boolean;
}) {
  const inputId = useId();
  const input = useRef<HTMLInputElement>(null);
  const rules = MEDIA_UPLOAD_RULES[purpose];

  return (
    <div className="space-y-3">
      <input
        ref={input}
        id={inputId}
        type="file"
        className="sr-only"
        tabIndex={-1}
        aria-hidden
        multiple={rules.maxFiles > 1}
        accept={mediaAcceptAttribute(purpose)}
        onChange={(event) => {
          upload.add(Array.from(event.target.files ?? []));
          event.target.value = "";
        }}
      />
      <Button
        type="button"
        variant="outline"
        size="sm"
        disabled={!upload.canAddMore}
        onClick={() => input.current?.click()}
      >
        <ImagePlus aria-hidden />
        {label}
      </Button>

      {upload.problems.length > 0 ? (
        <p role="alert" className="text-destructive text-sm">
          {upload.problems.join(" ")}
        </p>
      ) : null}

      {upload.entries.length > 0 ? (
        <ul className="grid list-none gap-3 sm:grid-cols-2">
          {upload.entries.map((entry) => (
            <li
              key={entry.id}
              className="border-border flex gap-3 border p-2"
              data-status={entry.status}
            >
              {/* A local blob preview: next/image cannot optimise it. */}
              {/* eslint-disable-next-line @next/next/no-img-element */}
              <img
                src={entry.previewUrl}
                alt=""
                className="size-16 shrink-0 object-cover"
              />
              <div className="min-w-0 flex-1 space-y-1.5">
                <p className="truncate text-xs font-medium">{entry.fileName}</p>
                {entry.status === "uploading" ? (
                  <p
                    role="status"
                    className="text-muted-foreground flex items-center gap-1.5 text-xs"
                  >
                    <Loader2 aria-hidden className="size-3 animate-spin" />
                    Uploading {entry.progress}%
                  </p>
                ) : null}
                {entry.status === "error" ? (
                  <p role="alert" className="text-destructive text-xs">
                    {entry.error}
                  </p>
                ) : null}
                {withAlt && entry.status === "done" ? (
                  <Input
                    aria-label={`Description of ${entry.fileName}`}
                    placeholder="Describe this image"
                    maxLength={200}
                    value={entry.alt}
                    onChange={(event) =>
                      upload.setAlt(entry.id, event.target.value)
                    }
                    className="h-8 text-xs"
                  />
                ) : null}
              </div>
              <Button
                type="button"
                variant="ghost"
                size="icon"
                aria-label={`Remove ${entry.fileName}`}
                onClick={() => upload.remove(entry.id)}
              >
                <X aria-hidden />
              </Button>
            </li>
          ))}
        </ul>
      ) : null}
    </div>
  );
}
