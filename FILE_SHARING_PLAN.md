# FILE_SHARING_PLAN — file sharing for ChatRoom (.NET 10 + React)

> Phase 0 deliverable: investigation + design only. No code changed. Django untouched.
> I will NOT commit; you handle commits. I will tell you to `pg_dump` before any migration.

## 1. How things work TODAY (findings)

### 1a. How a message is saved and sent over the WebSocket
- The browser opens a raw WebSocket to `ws/chat/{slug}/?token=<access>` (`frontend/src/pages/ChatPage.jsx:40`).
- `ChatWebSocketMiddleware.InvokeAsync` authenticates the token, checks room access, accepts the socket, then loops in `ReceiveLoop` (`Middleware/ChatWebSocketMiddleware.cs`).
- On a `{type:"message", message:"..."}` frame it calls `IRealtimeService.SaveMessageAsync(user, room, content, ct)` (`Realtime/RealtimeService.cs:45`).
- `SaveMessageAsync`:
  1. Re-checks `CanAccessAsync` (defense in depth).
  2. Inserts a `Message` row (`chat_message`) and saves.
  3. Bulk-creates a `Notification` for every room member except the sender.
  4. Returns a JSON frame `{type:"message", message_id, message, username, timestamp}` which the middleware broadcasts to the whole room group.
- Message history read path: `MessagesService.ListAsync` → `MessageQueries.ProjectAsync` (orders desc, takes N, reverses to ascending) and maps to `MessageDto` (`Dtos/ChatDtos.cs`). The same `MessageDto` shape is used by both the detail endpoint and the WS frame (frontend treats them the same).

### 1b. How room access is checked — ONE method already exists (reuse it)
- `IRoomAccessService` (`Services/RoomAccessService.cs`) is the single source of truth:
  - `GetAccessibleRoomBySlugAsync(userId, slug, ct)` → room or null (null ⇒ 404, never 403).
  - `CanAccessAsync(userId, roomId, ct)` → bool.
- Rule: `public` visible to all logged-in users; `private`/`direct` visible to members only.
- Already wired into list, detail, messages, WS connect, send, reactions, notifications.
- **Decision: file sharing will call these same methods. No new membership logic.**

### 1c. How messages can be deleted — NONE today
- There is **no** `HttpDelete` / delete endpoint anywhere in `Controllers/`. Messages can only be removed by direct DB manipulation.
- This matters for Phase 2: "deleting a message decrements ref_count inside a transaction." With no delete path, ref_count would never drop. **Open question Q1 below.**

### 1d. Config and secrets
- `appsettings.json` has empty `ConnectionStrings:Default` and `Jwt:SigningKey` by design.
- Real values live in **user-secrets** (`dotnet user-secrets`, id `chatroom-api-local`):
  - `ConnectionStrings:Default = Host=localhost;Port=5432;Database=chatapp_db;Username=postgres;Password=...`
  - `Jwt:SigningKey = ...`
- `Program.cs` reads config via `builder.Configuration` and throws if `Jwt:SigningKey` is missing.
- **File storage secrets (S3 endpoint, access key, secret, bucket) will be added the same way** (user-secrets / env `Storage__*`). Never in code/git.
- Packages present: EF Core 10, Npgsql 10, JwtBearer 10, Swashbuckle. **No S3 SDK yet** — Phase 1 adds `AWSSDK.S3`.
- No `docker-compose` file exists yet. Postgres 18 runs locally on 5432.

## 2. Design

### 2a. Storage
- `IFileStorage` interface (swap-friendly, like `IRoomConnectionManager`):
  - `Task<InitiatedUpload> InitiateAsync(key, contentType, partCount, ct)` → presigned URLs per part + upload id.
  - `Task<CompletedPart[]> ListPartsAsync(key, uploadId, ct)` → which parts already arrived (for resume).
  - `Task CompleteAsync(key, uploadId, parts, ct)`.
  - `Task AbortAsync(key, uploadId, ct)`.
  - `Task<PresignedDownload> PresignDownloadAsync(key, ttl, ct)` → 5-min URL with `Content-Disposition: attachment`, `X-Content-Type-Options: nosniff`.
  - `Task DeleteAsync(key, ct)`.
  - `Task<(Stream stream, long length)> OpenReadAsync(key, ct)` (server-side, for hashing/thumbnails).
- Real impl `S3FileStorage` uses `AWSSDK.S3` with a configurable `ServiceURL` ⇒ works with **Cloudflare R2 / AWS S3 / MinIO**.
- **Files never pass through the API.** Browser uploads/downloads straight to storage via presigned URLs.
- Local dev: add `docker-compose.yml` with a **MinIO** service (container `minio/minio`, ports 9000/9001, a `minio` bucket created via a small init). Postgres stays local (see Q4).

### 2b. Tables (new, snake_case, EF migration; no backfill)
- `stored_files` — `id`, `sha256` (char 64), `size` (bigint), `detected_mime`, `storage_key`, `status` (`pending`/`verified`/`rejected`), `ref_count` (int, default 0), `created_at`.
  - Unique index on `(sha256, size)` **filtered to `status = 'verified'`** (Postgres partial index) so only verified files are dedup targets.
- `message_attachments` — `id`, `message_id` (FK chat_message, cascade), `file_id` (FK stored_files), `original_name`, `kind` (`image`/`file`), `width`, `height`, `thumbnail_file_id` (FK stored_files, nullable).
  - A message can have several attachments (one row each).
- `file_uploads` — **needed but not in your list** (see Q2): `id` (the upload id), `user_id`, `room_id`, `storage_key`, `sha256` (nullable until Phase 2), `size`, `detected_mime`, `status` (`pending`/`completed`/`aborted`), `created_at`. Tracks in-flight uploads for `/complete`, `/abort`, ListParts resume, and the 24h cleanup. `stored_files` is created only at `/complete`.
- Thumbnails are just another `stored_files` row linked via `message_attachments.thumbnail_file_id`.

### 2c. Endpoints (all `[Authorize]`; membership via `IRoomAccessService`)
- `POST /api/files/init` — body `{name, size, mime, room_id, sha256?}`. Checks login, room access, size limit, per-user quota, rate limit. Creates `file_uploads` + `stored_files`(pending) and returns `{upload_id, file_id, part_size:8MB, urls:[...]}`.
- `GET  /api/files/{id}/parts` — returns already-arrived parts (ListParts) for resume after refresh.
- `POST /api/files/{id}/complete` — body `{parts:[{part_number, etag}]}`. Completes multipart, sets `stored_files.status=pending` (verification async).
- `POST /api/files/{id}/abort` — aborts multipart, deletes `file_uploads`/`stored_files` pending row.
- `GET  /api/files/{id}/download` — membership check on the file's message room; 5-min presigned attachment URL; non-member 404.
- (Phase 2) `POST /api/files/possession` — server returns 3 random 64KB ranges; client returns their SHA-256; server compares to storage.
- Message send stays on the **WebSocket**: frame gains `attachments:[{file_id, name, size, mime, kind}]`. Server validates each file (owner = sender via `file_uploads.user_id`, room matches, status verified/pending per Q3), creates the `Message` + `message_attachments`, increments `ref_count` in a transaction, and broadcasts the frame **with** an `attachments` array `[{id,name,size,mime,kind}]` (never sha256/storage_key).

### 2d. Type safety (magic numbers)
- After `/complete`, a background job opens the object, reads the first bytes, detects the real MIME (e.g. `mrmime`/manual magic table), and rejects mismatches + a blocklist (`exe,bat,cmd,msi,scr,ps1,sh,js,jar,apk`). SVG/HTML never inline.

### 2e. Limits (config `Storage:Limits:*`)
- `MaxFileSize` 100 MB, `MaxFilesPerMessage` 10, `PerUserQuota` 2 GB, `InitRateLimit` (per minute).

### 2f. Background services
- `UploadCleanupService` — every N min: delete `file_uploads` older than 24h (abort multipart + delete object) and `stored_files` uploaded-but-never-sent (ref_count 0) older than 24h.
- `FileVerificationService` — streams completed objects, computes SHA-256, sets verified/rejected; on mismatch deletes object.
- `ThumbnailService` (Phase 3) — server-side, after verified; max 320px; reject >50 MP.
- `RefCountCleanupService` (Phase 2) — delete stored object when ref_count has been 0 for 24h; row locked (`FOR UPDATE`) so delete vs dedup can't race.

### 2g. Frontend
- Attach button + drag/drop, multi-file, per-file progress with cancel/retry, 8MB parts / 3 parallel / 3 retries.
- Resume: on mount, ask `/parts` and send only missing parts.
- Image preview inline (jpeg/png/webp/gif only); everything else = download button with size.
- (Phase 2) SHA-256 in a Web Worker via `hash-wasm`, "Checking file..." progress, skip <512KB.
- (Phase 3) Standard/Original toggle, client resize to 1600px + WebP q0.8 + EXIF strip, size estimate.

## 3. Phase mapping
1. Storage + `file_uploads`/`stored_files`/`message_attachments` + init/parts/complete/abort/download + WS attachments + magic-number check + limits + cleanup + frontend attach/progress.
2. Dedup (hash in worker, possession check, verify job, ref_count, unique index, locked delete).
3. Image compression + server thumbnails (library choice — see Q5).

## 4. Decisions (resolved)
- **Q1 (resolved):** Add `DELETE /api/chat/messages/{id}/` (sender-only). It deletes the message and decrements `ref_count` for each attachment inside a transaction.
- **Q2 (resolved):** Add the `file_uploads` table to track in-flight uploads (complete/abort/resume/cleanup + ownership at send).
- **Q3 (resolved):** A message MAY reference a `pending` file. The attachment shows "processing"; if verification later rejects the file, that attachment fails (object deleted, not reusable).
- **Q4 (resolved):** `docker-compose.yml` runs **MinIO only**; Postgres stays local (18 on 5432).
- **Q5 (Phase 3, deferred):** Image library — **SkiaSharp** (MIT) vs **ImageSharp** (Apache-2.0, commercial license for >$1M-revenue orgs). I will ask again in Phase 3 before choosing.

## 5. Before any migration
- I will ask you to `pg_dump` `chatapp_db` first, and we test migrations on a restored copy.

## 6. Phase 1 conditions (approved)
1. A message may reference a `pending` file **only after** the multipart upload is completed AND the magic-number check passed (bytes must exist in storage). Never before.
2. If a file later becomes `rejected`, broadcast an `attachment_removed` frame to the room and clear the attachment row in the DB. Never silent.
3. Message delete: sender-only, idempotent (second delete is a no-op); one transaction decrements `ref_count` with a row lock on the stored file, cascades attachment rows, and broadcasts `message_deleted` to the room.
4. `pending` files ARE downloadable by room members. Thumbnails and dedup use `verified` files only.
5. All file endpoints use the single existing `IRoomAccessService`. No copied membership logic.
6. If the MinIO image fails to pull/start, STOP and tell you. Do not switch storage providers.
7. Commit `FILE_SHARING_PLAN.md` first, then small commits.
8. Before applying any migration, STOP and tell you to `pg_dump`; you will point me at a restored copy for testing.