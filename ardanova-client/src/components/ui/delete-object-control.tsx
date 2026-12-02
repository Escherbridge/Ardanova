"use client";

import { useState } from "react";

import { Button } from "~/components/ui/button";
import {
  Dialog,
  DialogClose,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
  DialogTrigger,
} from "~/components/ui/dialog";
import { describeMutationError } from "~/components/ui/query-error-copy";

interface DeleteObjectControlProps {
  /** "guild", "event" or "project": names the button and the failure sentence. */
  noun: string;
  /** The object's own name, shown in the question. */
  name: string;
  /** What deleting costs, in one sentence. */
  consequence: string;
  /** Deletes the object; a rejection keeps the dialog open with the server's plain sentence. */
  onDelete: () => Promise<unknown>;
  /** Runs once after the object is gone (leave the page). */
  onDeleted: () => void;
}

/** Owner-only delete with a confirm dialog that states the consequence; shown by the page only to the owner. */
export function DeleteObjectControl({
  noun,
  name,
  consequence,
  onDelete,
  onDeleted,
}: DeleteObjectControlProps) {
  const [open, setOpen] = useState(false);
  const [pending, setPending] = useState(false);
  const [refusal, setRefusal] = useState<string | null>(null);

  const confirm = async () => {
    setPending(true);
    setRefusal(null);
    try {
      await onDelete();
      setOpen(false);
      onDeleted();
    } catch (error) {
      setRefusal(describeMutationError(error, `delete the ${noun}`));
    } finally {
      setPending(false);
    }
  };

  return (
    <Dialog
      open={open}
      onOpenChange={(next) => {
        if (pending) return;
        setOpen(next);
        if (!next) setRefusal(null);
      }}
    >
      <DialogTrigger asChild>
        <Button type="button" variant="outline">
          Delete {noun}
        </Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Delete {name}?</DialogTitle>
          <DialogDescription>{consequence}</DialogDescription>
        </DialogHeader>
        {refusal ? (
          <p role="alert" className="text-destructive text-sm">
            {refusal}
          </p>
        ) : null}
        <DialogFooter>
          <DialogClose asChild>
            <Button type="button" variant="outline" disabled={pending}>
              Keep {noun}
            </Button>
          </DialogClose>
          <Button
            type="button"
            variant="destructive"
            disabled={pending}
            onClick={() => void confirm()}
          >
            {pending ? "Deleting…" : `Delete ${noun}`}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
