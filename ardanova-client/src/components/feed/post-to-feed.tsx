"use client";

import { useCallback, useId, useState } from "react";
import { Loader2 } from "lucide-react";

import { Button } from "~/components/ui/button";
import { Checkbox } from "~/components/ui/checkbox";
import { normalizeInternalReturnTo } from "~/lib/auth-navigation";
import { cn } from "~/lib/utils";
import { api, type RouterOutputs } from "~/trpc/react";

import type { ShareKind } from "./composer/composer-kinds";
import { describePublishError } from "./composer/publish-error";
import { announcementFor } from "./field-note-composer";

type PublishResult = RouterOutputs["feed"]["publish"];

/** Where a create page goes next: the `?returnTo=` the composer's "Create new…" link carries, else `fallback`. */
export function afterCreateHref(fallback: string): string {
  const returnTo = new URLSearchParams(window.location.search).get("returnTo");
  return normalizeInternalReturnTo(returnTo ?? undefined, "") ?? fallback;
}

interface Stalled {
  subjectId: string;
  proceed: () => void;
}

/**
 * The "Post to the feed" step of a create form. `afterCreate` runs once the create itself has succeeded: ticked, it
 * publishes the new object and then continues; if the publish fails the create stands, `stalled` is set, and
 * `retry` repeats only the publish.
 */
export function usePostToFeed(subjectKind: ShareKind) {
  const [checked, setChecked] = useState(true);
  const [stalled, setStalled] = useState<Stalled | null>(null);
  const publish = api.feed.publish.useMutation();

  const publishObject = useCallback(
    async (target: Stalled) => {
      try {
        await publish.mutateAsync({ subjectKind, subjectId: target.subjectId });
        setStalled(null);
        target.proceed();
      } catch {
        setStalled(target);
      }
    },
    [publish, subjectKind],
  );

  const afterCreate = useCallback(
    async (subjectId: string, proceed: () => void) => {
      if (!checked) {
        proceed();
        return;
      }
      await publishObject({ subjectId, proceed });
    },
    [checked, publishObject],
  );

  return {
    checked,
    setChecked,
    afterCreate,
    stalled: stalled !== null,
    publishing: publish.isPending,
    retry: () => (stalled ? publishObject(stalled) : Promise.resolve()),
    /** Leaves for the new object without the feed post. */
    continueWithout: () => stalled?.proceed(),
  };
}

/**
 * The checkbox (default on) and, after a failed publish, the notice that replaces it. `audienceLine` says who will
 * see the post, e.g. "Visible to everyone".
 */
export function PostToFeedControls({
  state,
  audienceLine,
  doneVerb = "Created",
  className,
}: {
  state: ReturnType<typeof usePostToFeed>;
  audienceLine: string;
  /** What already happened when the publish fails: "Created" (the default) or "Published". */
  doneVerb?: string;
  className?: string;
}) {
  const id = useId();

  if (state.stalled) {
    return (
      <div
        role="alert"
        className={cn(
          "border-destructive bg-destructive/10 flex flex-wrap items-center justify-between gap-3 border-2 p-3 text-sm",
          className,
        )}
      >
        <p>{doneVerb}. It could not be posted to the feed.</p>
        <div className="flex gap-2">
          <Button
            type="button"
            size="sm"
            variant="outline"
            disabled={state.publishing}
            onClick={() => void state.retry()}
          >
            {state.publishing ? (
              <Loader2 aria-hidden className="animate-spin" />
            ) : null}
            Try again
          </Button>
          <Button
            type="button"
            size="sm"
            variant="ghost"
            onClick={state.continueWithout}
          >
            Continue
          </Button>
        </div>
      </div>
    );
  }

  return (
    <div className={cn("flex items-start gap-1", className)}>
      <Checkbox
        id={id}
        checked={state.checked}
        onCheckedChange={(next) => state.setChecked(next === true)}
        aria-describedby={`${id}-audience`}
      />
      <div className="min-h-11 py-2.5">
        <label htmlFor={id} className="text-sm font-medium">
          Post to the feed
        </label>
        <p
          id={`${id}-audience`}
          className="text-muted-foreground text-xs leading-5"
        >
          {audienceLine}
        </p>
      </div>
    </div>
  );
}

/**
 * "Share to feed" on an object's page: opens a small field for optional words and publishes the object's one card.
 * Pass `canShare={false}` where the page already knows the viewer is not the creator or on the team; otherwise the
 * server decides and a refusal reads as a sentence.
 */
export function ShareToFeedButton({
  subjectKind,
  subjectId,
  canShare = true,
  className,
}: {
  subjectKind: ShareKind;
  subjectId: string;
  canShare?: boolean;
  className?: string;
}) {
  const id = useId();
  const [open, setOpen] = useState(false);
  const [words, setWords] = useState("");
  const [result, setResult] = useState<PublishResult | null>(null);
  const publish = api.feed.publish.useMutation({
    onSuccess: (done) => {
      setResult(done);
      setWords("");
      setOpen(false);
    },
  });

  if (!canShare) return null;

  const note = words.trim();
  return (
    <div className={cn("space-y-2", className)}>
      {open ? (
        <form
          className="border-border bg-card space-y-3 border p-3"
          onSubmit={(event) => {
            event.preventDefault();
            publish.mutate({
              subjectKind,
              subjectId,
              ...(note ? { content: note } : {}),
            });
          }}
        >
          <div className="space-y-1.5">
            <label htmlFor={id} className="text-sm font-medium">
              Add a note (optional)
            </label>
            <textarea
              id={id}
              value={words}
              rows={3}
              onChange={(event) => setWords(event.target.value)}
              className="border-border bg-background focus-visible:outline-ring block w-full border px-3 py-2 text-sm focus-visible:outline-2 focus-visible:outline-offset-1"
            />
          </div>
          {publish.isError ? (
            <p role="alert" className="text-sm">
              {describePublishError(publish.error)}
            </p>
          ) : null}
          <div className="flex gap-2">
            <Button type="submit" size="sm" disabled={publish.isPending}>
              {publish.isPending ? (
                <Loader2 aria-hidden className="animate-spin" />
              ) : null}
              Share
            </Button>
            <Button
              type="button"
              size="sm"
              variant="ghost"
              onClick={() => {
                setOpen(false);
                publish.reset();
              }}
            >
              Cancel
            </Button>
          </div>
        </form>
      ) : (
        <Button
          type="button"
          variant="outline"
          onClick={() => {
            setResult(null);
            setOpen(true);
          }}
        >
          Share to feed
        </Button>
      )}
      <p role="status" className="text-sm">
        {result ? announcementFor(result) : null}
      </p>
    </div>
  );
}
