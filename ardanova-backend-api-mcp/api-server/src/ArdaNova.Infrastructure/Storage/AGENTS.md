# Storage

## Private bucket design (Railway Storage Buckets)

Railway buckets have no public read, so the stored `PublicUrl` is `{S3_PUBLIC_BASE_URL}/{key}` where the base is the CLIENT route `/api/media` (e.g. `https://<client-domain>/api/media`), not the bucket.

- **Reads**: browser -> client `GET /api/media/[...key]` -> BFF `GET /api/media/{**key}` (`MediaController`) -> 302 to a 15 min presigned GET. The client route follows nothing: it relays the `Location` with a short private cache. Keys are gated by `MediaKeyPolicy`: malformed or traversal keys are 400; well-formed keys outside `PublicFolders` (`projects`, `posts`, `avatars`) are 404, so private uploads (no folder, `kyc/`, `receipts/`, ...) are never signed here and stay reachable only via the actor-checked `AttachmentsController` download-url. Rate-limited by the shared `media-read` policy (3000/min).
- **Auth choice**: the media route is unauthenticated (service key only between client and BFF) but only for the public-folder allowlist, because a session check would break `<img>` loads and SSR. Anything uploaded under `projects/` is treated as public project media; put private files in any other folder. Keys carry the whole actor id, the date and a full 128-bit GUID suffix. Revisit with a record lookup by `BucketPath` if per-object visibility is needed.
- **Uploads**: browsers PUT straight to the presigned URL, which needs bucket CORS. Railway supports `PutBucketCors`; `S3CorsInitializer` applies one PUT/GET/HEAD rule for `S3_CORS_ALLOWED_ORIGINS` on every boot (full replace = idempotent, failures only log a warning).
- **Addressing**: Railway endpoints are virtual-hosted (`S3_USE_PATH_STYLE=false`); older buckets need `true`. `S3_REGION` is the bucket `REGION` (`auto`).

- **Folders decide visibility**: uploads may name only `PublicFolders`, `PrivateFolders` (`attachments`) or no folder (private); `S3StorageService` refuses anything else and the client tRPC schema (`lib/contracts/upload-folders.ts`) is the same explicit enum. Add a folder in both places, public ones to `MediaKeyPolicy.PublicFolders` only if every file in it is meant for anyone.
