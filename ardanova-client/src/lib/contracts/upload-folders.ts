import { z } from "zod";

/** Folders whose files `/api/media` serves to anyone; mirrors MediaKeyPolicy.PublicFolders on the backend. */
export const PUBLIC_UPLOAD_FOLDERS = ["projects", "posts", "avatars"] as const;

/** Folders for private attachments: never signed by `/api/media`, read through the authenticated attachments path. */
export const PRIVATE_UPLOAD_FOLDERS = ["attachments"] as const;

/** An upload may name one of these or omit the folder (private root). Anything else is rejected. */
export const uploadFolderSchema = z.enum([
  ...PUBLIC_UPLOAD_FOLDERS,
  ...PRIVATE_UPLOAD_FOLDERS,
]);
