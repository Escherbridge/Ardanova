"use client";

import { useCallback, useEffect, useId, useRef, useState } from "react";
import { Loader2, Send } from "lucide-react";

import { Avatar, AvatarFallback, AvatarImage } from "~/components/ui/avatar";
import { Button } from "~/components/ui/button";
import { MediaUploader } from "~/components/media/media-uploader";
import { useMediaUpload } from "~/components/media/use-media-upload";
import { cn } from "~/lib/utils";
import { api, type RouterInputs, type RouterOutputs } from "~/trpc/react";

import { AudienceChip } from "./composer/audience-chip";
import { useComposeRequests } from "./composer/compose-request";
import {
  COMPOSER_KINDS,
  INTRODUCTION_KIND,
  SHARE_KINDS,
  UPDATE_PLACEHOLDERS,
  shareKindSpec,
  type ComposerKind,
  type ShareKind,
} from "./composer/composer-kinds";
import { ComposerSelect } from "./composer/composer-select";
import { HashtagTextarea } from "./composer/hashtag-textarea";
import { KindPicker } from "./composer/kind-picker";
import { ObjectPicker } from "./composer/object-picker";
import { describePublishError } from "./composer/publish-error";
import {
  useShareCandidates,
  type ShareCandidate,
} from "./composer/use-share-candidates";
import {
  useAskableTasks,
  useAttachableSubjects,
} from "./composer/use-composer-subjects";
import type { ComposerAuthor } from "./composer/composer-author";
import {
  audienceOptionsFor,
  audienceReadersLabel,
  audienceWithin,
  type AudienceContext,
  type FieldNoteAudience,
} from "./field-note-audience";

type PublishInput = RouterInputs["feed"]["publish"];
type PublishResult = RouterOutputs["feed"]["publish"];

/** Props contract for mounting lanes (Home, project page, work-item modal); see ./composer/AGENTS.md §Props. */
export interface FieldNoteComposerProps {
  /** Fixes the note to this project (no attach picker). */
  projectId?: string;
  /** The fixed project's status, so "Everyone" can say it waits for a DRAFT to publish. */
  projectStatus?: string;
  /** Fixes the note to this guild (no attach picker, no ask). */
  guildId?: string;
  /** Opens on "Ask for help" when "help"; defaults to "help" when `taskId` is given, else "note". */
  mode?: "note" | "help";
  /** Fixes the task an ask names, e.g. from the work-item modal; the composer then opens expanded. */
  taskId?: string;
  /** The signed-in person: the launcher's avatar. */
  author?: ComposerAuthor;
  /** Fires after every successful publish. */
  onPosted?: () => void;
  /** Fires with the server's answer after a publish; a host that supplies it owns refetching the stream. */
  onPublishResult?: (result: PublishResult) => void;
  className?: string;
}

const PLACEHOLDER_ROTATION_MS = 6000;

/** The one place to post: an update, an ask for help, something of mine, or an introduction. See ./composer/AGENTS.md. */
export function FieldNoteComposer({
  projectId,
  projectStatus,
  guildId,
  mode,
  taskId,
  author,
  onPosted,
  onPublishResult,
  className,
}: FieldNoteComposerProps) {
  const baseId = useId();
  const fieldId = `${baseId}-words`;
  const fieldLabelId = `${baseId}-words-label`;
  const reasonId = `${baseId}-why`;
  const utils = api.useUtils();

  const fixedAttachment = projectId
    ? ({ kind: "project", id: projectId } as const)
    : guildId
      ? ({ kind: "guild", id: guildId } as const)
      : null;
  const startsAsking = mode === "help" || Boolean(taskId);
  const fixedTask = Boolean(taskId);
  // A fixed ask (work-item modal) has nothing to choose; a fixed project or guild has no "something of mine".
  const options = fixedTask
    ? COMPOSER_KINDS.filter((option) => option.id === "ask")
    : fixedAttachment
      ? COMPOSER_KINDS.filter(
          (option) =>
            option.id === "update" ||
            (option.id === "ask" && fixedAttachment.kind === "project"),
        )
      : COMPOSER_KINDS;

  const [open, setOpen] = useState(startsAsking);
  const [kind, setKind] = useState<ComposerKind>(
    startsAsking ? "ask" : "update",
  );
  const [introductionOffered, setIntroductionOffered] = useState(false);
  const [content, setContent] = useState("");
  const [audience, setAudience] = useState<FieldNoteAudience>("PUBLIC");
  const [chosenAttachment, setChosenAttachment] = useState<{
    kind: "project" | "guild";
    id: string;
  } | null>(null);
  const [picked, setPicked] = useState<ShareCandidate | null>(null);
  const [announcement, setAnnouncement] = useState("");
  const [placeholderIndex, setPlaceholderIndex] = useState(0);

  const launcher = useRef<HTMLButtonElement>(null);
  const focusOnOpen = useRef(false);
  const form = useRef<HTMLFormElement>(null);

  const isUpdate = kind === "update";
  const isAsk = kind === "ask";
  const isShare = kind === "share";
  const isIntroduction = kind === "introduction";
  const pickedKinds: readonly ShareKind[] = !open
    ? []
    : isAsk && !fixedTask
      ? ["TASK"]
      : isShare
        ? SHARE_KINDS.map((spec) => spec.kind)
        : [];
  const shareCandidates = useShareCandidates(pickedKinds);
  const candidates = fixedAttachment
    ? shareCandidates.candidates.filter(
        (row) => row.kind !== "TASK" || row.projectId === fixedAttachment.id,
      )
    : shareCandidates.candidates;
  const subjects = useAttachableSubjects(
    open && isUpdate && fixedAttachment === null,
  );
  // The work-item modal names its task from the project's askable list, the same read it already makes.
  const fixedTaskTitle = useAskableTasks(
    projectId ?? null,
    open && fixedTask,
  ).all.find((task) => task.id === taskId)?.title;

  const attachment = fixedAttachment ?? chosenAttachment;
  const audienceContext: AudienceContext = attachment?.kind ?? null;
  const audienceOptions = audienceOptionsFor(audienceContext);
  const visibility = audienceWithin(audience, audienceOptions);
  const attachedProjectStatus =
    attachment?.kind !== "project"
      ? undefined
      : fixedAttachment?.kind === "project"
        ? projectStatus
        : subjects.projects.find((project) => project.id === attachment.id)
            ?.status;

  const images = useMediaUpload("post");
  const publish = api.feed.publish.useMutation({
    onSuccess: (result) => {
      setContent("");
      images.reset();
      setPicked(null);
      setAnnouncement(announcementFor(result));
      if (!fixedTask && !startsAsking) setOpen(false);
      if (introductionOffered) {
        setIntroductionOffered(false);
        setKind("update");
      }
      onPosted?.();
      if (onPublishResult) onPublishResult(result);
      else {
        void utils.feed.getPage.invalidate();
        void utils.feed.newSince.invalidate();
        launcher.current?.focus();
      }
    },
  });

  const words = content.trim();
  const askTargetId = fixedTask ? (taskId ?? null) : (picked?.id ?? null);
  const input: PublishInput | null = (() => {
    if (isUpdate) {
      if (!words) return null;
      return {
        subjectKind: "NOTE",
        content: words,
        visibility,
        ...(images.uploaded.length > 0
          ? {
              media: images.uploaded.map((image) => ({
                bucketPath: image.bucketPath,
                ...(image.alt.trim() ? { alt: image.alt.trim() } : {}),
              })),
            }
          : {}),
        ...(attachment?.kind === "project" ? { projectId: attachment.id } : {}),
        ...(attachment?.kind === "guild" ? { guildId: attachment.id } : {}),
      };
    }
    if (isIntroduction) {
      return words ? { subjectKind: "MEMBER", content: words } : null;
    }
    if (isAsk) {
      if (!askTargetId || !words) return null;
      return {
        subjectKind: "TASK",
        subjectId: askTargetId,
        ask: true,
        content: words,
      };
    }
    if (!picked) return null;
    return {
      subjectKind: picked.kind,
      subjectId: picked.id,
      ...(words ? { content: words } : {}),
    };
  })();

  const submitLabel = isUpdate
    ? "Post update"
    : isAsk
      ? "Ask for help"
      : isIntroduction
        ? "Post introduction"
        : picked
          ? `Share ${shareKindSpec(picked.kind).label.toLowerCase()}`
          : "Share";
  const reason = input
    ? null
    : isShare && !picked
      ? "Pick something to share first"
      : isAsk && !askTargetId
        ? "Pick a task first"
        : "Write something first";
  const waitingForImages = input !== null && images.isUploading;
  const canSubmit = input !== null && !publish.isPending && !images.isUploading;

  const focusFirstControl = useCallback(() => {
    const radio = form.current?.querySelector<HTMLElement>(
      '[role="radio"][tabindex="0"]',
    );
    (radio ?? form.current?.querySelector<HTMLElement>("textarea"))?.focus();
  }, []);

  // Focus follows an open that a person asked for, once the sheet is on screen.
  useEffect(() => {
    if (!open || !focusOnOpen.current) return;
    focusOnOpen.current = false;
    focusFirstControl();
    form.current?.scrollIntoView?.({ block: "center", behavior: "smooth" });
  }, [open, kind, focusFirstControl]);

  const onComposeRequest = useCallback(
    (request: { introduction?: boolean }) => {
      if (request.introduction) {
        setIntroductionOffered(true);
        setKind("introduction");
      }
      focusOnOpen.current = true;
      setOpen(true);
      // Already open: no state change, so focus directly.
      if (open && !request.introduction) {
        focusOnOpen.current = false;
        focusFirstControl();
      }
    },
    [open, focusFirstControl],
  );
  useComposeRequests(onComposeRequest);

  // The update field's hint rotates while it is empty; the first render is fixed so server and client agree.
  useEffect(() => {
    if (!open || !isUpdate || words) return;
    const timer = window.setInterval(
      () => setPlaceholderIndex((index) => index + 1),
      PLACEHOLDER_ROTATION_MS,
    );
    return () => window.clearInterval(timer);
  }, [open, isUpdate, words]);

  const chooseKind = (next: ComposerKind) => {
    setKind(next);
    setPicked(null);
    publish.reset();
    setAnnouncement("");
  };

  const kindOptions = introductionOffered
    ? [...options, INTRODUCTION_KIND]
    : options;
  const placeholder = isUpdate
    ? UPDATE_PLACEHOLDERS[placeholderIndex % UPDATE_PLACEHOLDERS.length]
    : isAsk
      ? "What do you need help with?"
      : isIntroduction
        ? "Who are you and what are you working on?"
        : "Add a note (optional)";
  const fieldLabel = isUpdate
    ? "Your update"
    : isAsk
      ? "Your ask"
      : isIntroduction
        ? "Your introduction"
        : "Your note";

  if (!open) {
    return (
      <div className={cn("space-y-1.5", className)}>
        <div className="flex items-center gap-3">
          <Avatar className="border-border size-9 border">
            {author?.image ? <AvatarImage src={author.image} alt="" /> : null}
            <AvatarFallback className="text-xs font-semibold">
              {initialsOf(author?.name)}
            </AvatarFallback>
          </Avatar>
          <button
            ref={launcher}
            type="button"
            onClick={() => {
              focusOnOpen.current = true;
              setOpen(true);
            }}
            className="border-border bg-card text-muted-foreground hover:border-foreground focus-visible:outline-ring min-h-11 flex-1 border px-4 text-left text-sm transition-colors focus-visible:outline-2 focus-visible:outline-offset-2"
          >
            Post an update
          </button>
        </div>
        {/* What the server answered, e.g. "Posted. Visible to everyone." */}
        <p
          role="status"
          className={cn(
            "text-muted-foreground pl-12 text-sm",
            !announcement && "sr-only",
          )}
        >
          {announcement}
        </p>
      </div>
    );
  }

  return (
    <form
      ref={form}
      data-kind={kind}
      className={cn(
        "bg-card border-border focus-within:border-foreground relative border transition-colors",
        className,
      )}
      onSubmit={(event) => {
        event.preventDefault();
        if (canSubmit && input) publish.mutate(input);
      }}
    >
      {/* The sheet previews the card it becomes: an ask gets the help card's red rule. */}
      <span
        aria-hidden
        className={cn(
          "bg-primary pointer-events-none absolute inset-y-[-1px] -left-px z-10 w-[3px] origin-top transition-transform duration-300 ease-out motion-reduce:transition-none",
          isAsk ? "scale-y-100" : "scale-y-0",
        )}
      />

      {kindOptions.length > 1 ? (
        <KindPicker
          baseId={baseId}
          value={kind}
          onChange={chooseKind}
          options={kindOptions}
        />
      ) : null}

      {isShare ? (
        <ObjectPicker
          label="Your items"
          kinds={SHARE_KINDS.map((spec) => spec.kind)}
          candidates={candidates}
          isLoading={shareCandidates.isLoading}
          hasFailure={shareCandidates.hasFailure}
          value={picked?.key ?? null}
          onChange={setPicked}
        />
      ) : null}

      {isAsk && !fixedTask ? (
        <ObjectPicker
          label="Your open tasks"
          kinds={["TASK"]}
          candidates={candidates}
          isLoading={shareCandidates.isLoading}
          hasFailure={shareCandidates.hasFailure}
          value={picked?.key ?? null}
          onChange={setPicked}
        />
      ) : null}

      {isAsk && fixedTask && fixedTaskTitle ? (
        <p className="border-border flex min-w-0 items-center gap-2 border-b px-4 py-2 text-sm">
          <span className="text-muted-foreground shrink-0 font-mono text-xs font-semibold tracking-[0.08em] uppercase">
            Task
          </span>
          <span className="truncate font-medium">{fixedTaskTitle}</span>
        </p>
      ) : null}

      <span id={fieldLabelId} className="sr-only">
        {fieldLabel}
      </span>
      <HashtagTextarea
        id={fieldId}
        value={content}
        labelledBy={fieldLabelId}
        placeholder={placeholder}
        onChange={(next) => {
          setContent(next);
          setAnnouncement("");
        }}
      />

      {isUpdate ? (
        <div className="px-4 pb-3">
          <MediaUploader upload={images} purpose="post" />
        </div>
      ) : null}

      <div className="border-border flex flex-wrap items-center gap-x-4 gap-y-2 border-t border-dashed px-4 py-3">
        {isUpdate ? (
          <>
            {fixedAttachment === null ? (
              <ComposerSelect
                label="Attach"
                value={
                  chosenAttachment
                    ? `${chosenAttachment.kind}:${chosenAttachment.id}`
                    : ""
                }
                onChange={(value) =>
                  setChosenAttachment(parseAttachment(value))
                }
              >
                <option value="">None</option>
                {subjects.projects.length > 0 ? (
                  <optgroup label="Projects">
                    {subjects.projects.map((project) => (
                      <option key={project.id} value={`project:${project.id}`}>
                        {project.name}
                      </option>
                    ))}
                  </optgroup>
                ) : null}
                {subjects.guilds.length > 0 ? (
                  <optgroup label="Guilds">
                    {subjects.guilds.map((guild) => (
                      <option key={guild.id} value={`guild:${guild.id}`}>
                        {guild.name}
                      </option>
                    ))}
                  </optgroup>
                ) : null}
              </ComposerSelect>
            ) : null}
            <AudienceChip
              value={visibility}
              options={audienceOptions}
              onChange={setAudience}
              projectIsDraft={attachedProjectStatus === "DRAFT"}
            />
          </>
        ) : isIntroduction ? (
          <p className="text-muted-foreground text-sm">
            Visible to: everyone signed in
          </p>
        ) : (
          <p className="text-muted-foreground text-sm">
            Visible to:{" "}
            {picked?.audience
              ? audienceReadersLabel(picked.audience)
              : `whoever can see the ${isAsk ? "task" : picked ? shareKindSpec(picked.kind).label.toLowerCase() : "item"}`}
          </p>
        )}

        <div className="ml-auto flex items-center gap-2">
          {!fixedTask && !startsAsking ? (
            <Button
              type="button"
              variant="ghost"
              size="sm"
              onClick={() => {
                setOpen(false);
                launcher.current?.focus();
              }}
            >
              Cancel
            </Button>
          ) : null}
          <Button
            type="submit"
            size="sm"
            disabled={!canSubmit}
            aria-describedby={
              canSubmit || publish.isPending ? undefined : reasonId
            }
          >
            {publish.isPending ? (
              <Loader2 aria-hidden className="animate-spin" />
            ) : (
              <Send aria-hidden />
            )}
            {submitLabel}
          </Button>
        </div>
        <p id={reasonId} className="sr-only">
          {waitingForImages ? "Waiting for images to finish uploading" : reason}
        </p>
      </div>

      {publish.isError ? (
        <p
          role="alert"
          className="border-destructive bg-destructive/10 text-foreground mx-4 mb-3 border-2 p-3 text-sm leading-6"
        >
          {describePublishError(publish.error)}
        </p>
      ) : null}

      <p
        role="status"
        className={cn(
          "text-muted-foreground px-4 pb-3 text-sm",
          !announcement && "sr-only",
        )}
      >
        {announcement}
      </p>
    </form>
  );
}

/** What a publish did, in one sentence; `Updated`/`Unchanged` mean the object already had its card. */
export function announcementFor(result: PublishResult): string {
  const readers = `Visible to ${audienceReadersLabel(result.audience)}.`;
  switch (result.outcome) {
    case "Updated":
    case "Unchanged":
      return `Already in the feed — your note was added. ${readers}`;
    case "Restored":
      return `Back in the feed. ${readers}`;
    default:
      return `Posted. ${readers}`;
  }
}

function initialsOf(name: string | null | undefined): string {
  const letters = (name ?? "")
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((part) => part[0].toUpperCase())
    .join("");
  return letters || "·";
}

function parseAttachment(
  value: string,
): { kind: "project" | "guild"; id: string } | null {
  const separator = value.indexOf(":");
  if (separator < 0) return null;
  const kind = value.slice(0, separator);
  const id = value.slice(separator + 1);
  if (!id) return null;
  return kind === "project" || kind === "guild" ? { kind, id } : null;
}
