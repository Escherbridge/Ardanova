# Media components

One upload flow for every image surface (post composer, avatar, project edit; project create keeps its own wizard code).

- **Purpose, not folder.** `useMediaUpload(purpose)` asks `attachment.getUploadUrl { purpose }`; the server maps purpose to the
  storage folder and enforces that purpose's types and size (`MEDIA_UPLOAD_RULES` in `lib/contracts/media-upload.ts`, read by
  the picker and by the router). A client can no longer file a document under a public prefix. This is the "smallest correct"
  fix for the `/api/media` hole; a record-based check (look up the attachment by BucketPath) is deferred.
- **Ownership at the write.** Whoever stores a key checks it is the caller's own, in the right folder: `profile.updateAvatar`
  (`isOwnUpload`) and the .NET feed publish (`FeedPostMedia.IsAllowedKey`, `UserStoragePrefix`). Reads re-check on the way out.
- **Reads** go through `/api/media/<key>` (`mediaUrl`), a 302 to a short-lived signed GET for public folders only.
- **Storage down** (409 not configured, or 5xx) surfaces as `SERVICE_UNAVAILABLE` with one fixed sentence; forms carry on
  without the picture.
- Post images live in `Post.metadata` as `{"media":[{"bucketPath","alt"}]}`; cards expose them as `media`
  (see `ArdaNova.Application/Feed/AGENTS.md`).
