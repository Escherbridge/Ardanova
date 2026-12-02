"use client";

import { useCallback, useEffect, useRef, useState } from "react";

import {
  MEDIA_UPLOAD_RULES,
  mediaFileProblem,
  type MediaUploadPurpose,
} from "~/lib/contracts/media-upload";
import { api } from "~/trpc/react";

export interface MediaEntry {
  id: string;
  fileName: string;
  contentType: string;
  /** Local object URL so the picture shows before and during the upload. */
  previewUrl: string;
  alt: string;
  status: "uploading" | "done" | "error";
  /** 0-100 while uploading. */
  progress: number;
  error?: string;
  /** Set once the PUT succeeded; the key the owning record stores. */
  bucketPath?: string;
  /** The URL the storage service reported for the stored file. */
  publicUrl?: string;
}

/** PUTs `file` to a presigned URL, reporting progress; rejects with a readable message. */
export type PutFile = (
  target: { uploadUrl: string; headers?: Record<string, string> },
  file: File,
  onProgress: (percent: number) => void,
) => Promise<void>;

/** XMLHttpRequest, because fetch cannot report upload progress. */
export const putFileWithProgress: PutFile = (target, file, onProgress) =>
  new Promise((resolve, reject) => {
    const request = new XMLHttpRequest();
    request.open("PUT", target.uploadUrl);
    request.setRequestHeader("Content-Type", file.type);
    for (const [name, value] of Object.entries(target.headers ?? {}))
      request.setRequestHeader(name, value);
    request.upload.onprogress = (event) => {
      if (event.lengthComputable)
        onProgress(Math.round((event.loaded / event.total) * 100));
    };
    request.onload = () =>
      request.status >= 200 && request.status < 300
        ? resolve()
        : reject(new Error(`Upload failed (${request.status}).`));
    request.onerror = () => reject(new Error("The connection dropped."));
    request.send(file);
  });

/**
 * The one upload flow: validate against the purpose's rules, ask the server for a presigned URL
 * (the server picks the folder from `purpose`), PUT with progress, and keep the entries for the
 * owning form. See components/media/AGENTS.md.
 */
export function useMediaUpload(
  purpose: MediaUploadPurpose,
  { putFile = putFileWithProgress }: { putFile?: PutFile } = {},
) {
  const rules = MEDIA_UPLOAD_RULES[purpose];
  const { mutateAsync: requestUploadUrl } =
    api.attachment.getUploadUrl.useMutation();
  const [entries, setEntries] = useState<MediaEntry[]>([]);
  const [problems, setProblems] = useState<string[]>([]);
  const previews = useRef(new Set<string>());
  const counter = useRef(0);
  const count = useRef(0);

  const patch = useCallback((id: string, change: Partial<MediaEntry>) => {
    setEntries((current) =>
      current.map((entry) =>
        entry.id === id ? { ...entry, ...change } : entry,
      ),
    );
  }, []);

  const upload = useCallback(
    async (id: string, file: File) => {
      try {
        const target = await requestUploadUrl({
          fileName: file.name,
          contentType: file.type,
          fileSize: file.size,
          purpose,
        });
        await putFile(target, file, (progress) => patch(id, { progress }));
        patch(id, {
          status: "done",
          progress: 100,
          bucketPath: target.bucketPath,
          publicUrl: target.publicUrl,
        });
      } catch (error) {
        patch(id, {
          status: "error",
          error: error instanceof Error ? error.message : "The upload failed.",
        });
      }
    },
    [purpose, putFile, patch, requestUploadUrl],
  );

  const add = useCallback(
    (files: readonly File[]) => {
      const found: string[] = [];
      let room = rules.maxFiles - count.current;
      for (const file of files) {
        const problem = mediaFileProblem(purpose, file);
        if (problem) {
          found.push(problem);
          continue;
        }
        if (room <= 0) {
          found.push(`You can add up to ${rules.maxFiles}.`);
          break;
        }
        room -= 1;
        count.current += 1;
        counter.current += 1;
        const id = `media-${counter.current}`;
        const previewUrl = URL.createObjectURL(file);
        previews.current.add(previewUrl);
        setEntries((current) => [
          ...current,
          {
            id,
            fileName: file.name,
            contentType: file.type,
            previewUrl,
            alt: "",
            status: "uploading",
            progress: 0,
          },
        ]);
        void upload(id, file);
      }
      setProblems(found);
    },
    [purpose, rules.maxFiles, upload],
  );

  const remove = useCallback((id: string) => {
    setEntries((current) => {
      const gone = current.find((entry) => entry.id === id);
      if (gone) {
        URL.revokeObjectURL(gone.previewUrl);
        previews.current.delete(gone.previewUrl);
        count.current -= 1;
      }
      return current.filter((entry) => entry.id !== id);
    });
    setProblems([]);
  }, []);

  const setAlt = useCallback(
    (id: string, alt: string) => patch(id, { alt }),
    [patch],
  );

  const reset = useCallback(() => {
    for (const url of previews.current) URL.revokeObjectURL(url);
    previews.current.clear();
    count.current = 0;
    setEntries([]);
    setProblems([]);
  }, []);

  useEffect(() => {
    const live = previews.current;
    return () => {
      for (const url of live) URL.revokeObjectURL(url);
    };
  }, []);

  return {
    entries,
    problems,
    add,
    remove,
    setAlt,
    reset,
    isUploading: entries.some((entry) => entry.status === "uploading"),
    /** Finished uploads, in order: what the owning record should store. */
    uploaded: entries.filter(
      (entry): entry is MediaEntry & { bucketPath: string } =>
        entry.status === "done" && Boolean(entry.bucketPath),
    ),
    canAddMore: entries.length < rules.maxFiles,
  };
}

export type MediaUpload = ReturnType<typeof useMediaUpload>;
