import { mediaUrl } from "~/lib/contracts/media-upload";

/** A post's images, read through `/api/media`; one fills the card width, several tile two across. */
export function PostMediaStrip({
  media,
}: {
  media:
    | readonly { bucketPath: string; alt?: string | null }[]
    | null
    | undefined;
}) {
  if (!media || media.length === 0) return null;
  return (
    <ul
      aria-label="Images"
      className={
        media.length === 1
          ? "mt-3 list-none"
          : "mt-3 grid list-none grid-cols-2 gap-2"
      }
    >
      {media.map((item) => (
        <li key={item.bucketPath}>
          {/* next/image is not used: media is served by a signed redirect from /api/media. */}
          {/* eslint-disable-next-line @next/next/no-img-element */}
          <img
            src={mediaUrl(item.bucketPath)}
            alt={item.alt ?? ""}
            loading="lazy"
            className="border-border max-h-96 w-full border object-cover"
          />
        </li>
      ))}
    </ul>
  );
}
