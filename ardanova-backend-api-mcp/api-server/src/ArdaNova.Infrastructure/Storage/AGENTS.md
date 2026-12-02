# Storage

## Private bucket design (Railway Storage Buckets)

Railway buckets have no public read, so the stored `PublicUrl` is `{S3_PUBLIC_BASE_URL}/{key}` where the base is the CLIENT route `/api/media` (e.g. `https://<client-domain>/api/media`), not the bucket.

- **Reads**: browser -> client `GET /api/media/[...key]` -> BFF `GET /api/media/{**key}` (`MediaController`) -> 302 to a 15 min presigned GET. The client route follows nothing: it relays the `Location` with a short private cache. Keys are gated by `MediaKeyPolicy` (shape `[folder/]user_<id>/yyyyMMdd/file`, no traversal); anything else is 400.
- **Auth choice**: media route is unauthenticated (service key only between client and BFF). Public posts/projects show media to anyone who can see the page, and a session check would break `<img>` loads and SSR. Protection is the unguessable key (whole actor id + date + random suffix). Revisit with signed/owner-aware URLs if private attachments ship.
- **Uploads**: browsers PUT straight to the presigned URL, which needs bucket CORS. Railway supports `PutBucketCors`; `S3CorsInitializer` applies one PUT/GET/HEAD rule for `S3_CORS_ALLOWED_ORIGINS` on every boot (full replace = idempotent, failures only log a warning).
- **Addressing**: Railway endpoints are virtual-hosted (`S3_USE_PATH_STYLE=false`); older buckets need `true`. `S3_REGION` is the bucket `REGION` (`auto`).
