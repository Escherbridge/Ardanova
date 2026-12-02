"use client";

import { useState } from "react";
import { toast } from "sonner";

import { Button } from "~/components/ui/button";
import { describeMutationError } from "~/components/ui/query-error-copy";
import { api } from "~/trpc/react";

/** "Remove my note" / "Remove my introduction": clears the reader's own words from this card (the card itself stays). */
export function WithdrawWordsButton({
  cardId,
  words = "note",
}: {
  cardId: string;
  words?: "note" | "introduction";
}) {
  const utils = api.useUtils();
  const [removed, setRemoved] = useState(false);
  const withdraw = api.feed.withdrawWords.useMutation({
    onSuccess: () => {
      setRemoved(true);
      void utils.feed.getPage.invalidate();
    },
    onError: (error) =>
      toast.error(describeMutationError(error, `remove your ${words}`)),
  });

  if (removed) return null;
  return (
    <Button
      type="button"
      variant="ghost"
      size="sm"
      disabled={withdraw.isPending}
      onClick={() => withdraw.mutate({ cardId })}
    >
      Remove my {words}
    </Button>
  );
}
