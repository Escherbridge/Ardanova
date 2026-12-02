"use client";

import { useEffect, useRef } from "react";
import { toast } from "sonner";

import { MediaUploader } from "~/components/media/media-uploader";
import { useMediaUpload } from "~/components/media/use-media-upload";
import { Avatar, AvatarFallback, AvatarImage } from "~/components/ui/avatar";
import { Button } from "~/components/ui/button";
import { describeMutationError } from "~/components/ui/query-error-copy";
import { api } from "~/trpc/react";

/**
 * Profile photo: upload replaces it, remove clears it. With no uploaded photo the stored image is
 * still the sign-in provider's, so the avatar everywhere falls back to that, then to initials.
 */
export function AvatarEditor({
  image,
  name,
  onChanged,
}: {
  image: string | null | undefined;
  name: string | null | undefined;
  onChanged: () => Promise<void>;
}) {
  const upload = useMediaUpload("avatar");
  const saved = useRef(new Set<string>());
  const updateAvatar = api.profile.updateAvatar.useMutation({
    onSuccess: async () => {
      upload.reset();
      await onChanged();
      toast.success("Photo updated.");
    },
    onError: (error) =>
      toast.error(describeMutationError(error, "update your photo")),
  });
  const removeAvatar = api.profile.removeAvatar.useMutation({
    onSuccess: async () => {
      await onChanged();
      toast.success("Photo removed.");
    },
    onError: (error) =>
      toast.error(describeMutationError(error, "remove your photo")),
  });

  // The upload finished: point the profile at it, once.
  const finished = upload.uploaded[0]?.bucketPath;
  const { mutate } = updateAvatar;
  useEffect(() => {
    if (!finished || saved.current.has(finished)) return;
    saved.current.add(finished);
    mutate({ bucketPath: finished });
  }, [finished, mutate]);

  const initials =
    (name ?? "")
      .split(/\s+/)
      .filter(Boolean)
      .slice(0, 2)
      .map((part) => part[0]?.toUpperCase())
      .join("") || "·";

  return (
    <div className="flex flex-wrap items-start gap-4">
      <Avatar className="border-border size-20 border">
        {image ? <AvatarImage src={image} alt="Your photo" /> : null}
        <AvatarFallback className="text-lg font-semibold">
          {initials}
        </AvatarFallback>
      </Avatar>
      <div className="space-y-2">
        <MediaUploader
          upload={upload}
          purpose="avatar"
          label={image ? "Replace photo" : "Upload photo"}
          withAlt={false}
        />
        {image ? (
          <Button
            type="button"
            variant="ghost"
            size="sm"
            disabled={removeAvatar.isPending}
            onClick={() => removeAvatar.mutate()}
          >
            Remove photo
          </Button>
        ) : null}
      </div>
    </div>
  );
}
