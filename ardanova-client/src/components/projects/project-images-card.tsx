"use client";

import { X } from "lucide-react";

import { MediaUploader } from "~/components/media/media-uploader";
import type { MediaUpload } from "~/components/media/use-media-upload";
import { Button } from "~/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "~/components/ui/card";
import { mediaUrl } from "~/lib/contracts/media-upload";
import type { ProjectMediaItem } from "~/lib/contracts/project-create-contract";
import { safeExternalUrl } from "~/lib/utils";

/** The edit form's images: the ones already on the project (removable) plus new uploads; replacing is remove then add. */
export function ProjectImagesCard({
  kept,
  onRemove,
  upload,
}: {
  kept: readonly ProjectMediaItem[];
  onRemove: (bucketPath: string) => void;
  upload: MediaUpload;
}) {
  const images = kept.filter((item) => item.kind === "image");
  return (
    <Card className="bg-card border-border">
      <CardHeader className="pb-3">
        <CardTitle className="text-lg">Images</CardTitle>
      </CardHeader>
      <CardContent className="space-y-4">
        {images.length > 0 ? (
          <ul className="grid list-none grid-cols-2 gap-3 sm:grid-cols-3">
            {images.map((item) => (
              <li key={item.bucketPath} className="relative">
                {/* Signed redirect from /api/media; next/image cannot optimise it. */}
                {/* eslint-disable-next-line @next/next/no-img-element */}
                <img
                  src={safeExternalUrl(item.url) ?? mediaUrl(item.bucketPath)}
                  alt={item.fileName || "Project image"}
                  loading="lazy"
                  className="border-border aspect-video w-full border object-cover"
                />
                <Button
                  type="button"
                  variant="outline"
                  size="icon"
                  className="bg-background absolute top-1 right-1 size-8"
                  aria-label={`Remove ${item.fileName || "image"}`}
                  onClick={() => onRemove(item.bucketPath)}
                >
                  <X aria-hidden />
                </Button>
              </li>
            ))}
          </ul>
        ) : null}
        <MediaUploader upload={upload} purpose="project" label="Add images" />
      </CardContent>
    </Card>
  );
}
