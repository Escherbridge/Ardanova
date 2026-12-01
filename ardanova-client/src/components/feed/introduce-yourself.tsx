"use client";

import { useState } from "react";

import { Button } from "~/components/ui/button";
import { api } from "~/trpc/react";

import { requestCompose } from "./composer/compose-request";

/**
 * One quiet card above the stream for a member who has not introduced themselves. Either button retires it for good;
 * nothing renders while the question loads or if it fails.
 */
export function IntroduceYourself({ enabled }: { enabled: boolean }) {
  const [retired, setRetired] = useState(false);

  const intro = api.feed.intro.useQuery(undefined, {
    enabled,
    retry: false,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
  });
  const dismiss = api.feed.dismissIntro.useMutation();

  if (!enabled || retired || !intro.data?.show) return null;

  const retire = () => {
    setRetired(true);
    dismiss.mutate();
  };

  return (
    <section
      aria-labelledby="introduce-yourself-heading"
      className="border-border bg-card flex flex-wrap items-center justify-between gap-x-6 gap-y-3 border border-dashed px-4 py-4 sm:px-5"
    >
      <div className="min-w-0">
        <h2 id="introduce-yourself-heading" className="text-base font-bold">
          Introduce yourself
        </h2>
        <p className="text-muted-foreground mt-1 text-sm">
          Tell the community who you are and what you want to work on.
        </p>
      </div>
      <div className="flex items-center gap-2">
        <Button type="button" variant="ghost" size="sm" onClick={retire}>
          Not now
        </Button>
        <Button
          type="button"
          variant="outline"
          size="sm"
          onClick={() => {
            requestCompose({ introduction: true });
            retire();
          }}
        >
          Write an introduction
        </Button>
      </div>
    </section>
  );
}
