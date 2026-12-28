# Activity 06: Document Libraries, Chunked Video Streaming (With Fallback) & Explorer Access

**Requirements Covered:** `LL-01`–`LL-03`, `LL-07`, `LL-08`, `LL-10`, `LL-14`, `SP-01`, `TR-05`, `TR-09`  
**Prerequisites:** Activity 05 passing.

---

## Goal
Implement database-backed document libraries with chunked BLOB uploads/downloads, major/minor draft/publish/preview file versioning, extension blacklist + malware scan hooks, **seekable video streaming for learning systems with graceful lazy-download fallback**, and **WebDAV or Explorer-compatible desktop mounting**.

---

## Task 1: Library Files, Metadata & Major/Minor Draft Versioning

1. Tables (`LibraryItems` + `LibraryFileVersions` + `FileChunks`):
   - Mirror Activity 05's lifecycle (`Draft`, `InReview`, `Published`, `Scheduled`, `Archived`) with `CurrentPublishedVersionId` vs. `LatestVersionId` (`v1.0` published, `v1.1` draft).
   - Store metadata: `FileName`, `Extension`, `NormalizedMimeType`, `SizeBytes`, `Sha256`, `FolderPath` (virtual DB path — never local disk!), custom library columns (same 15+ field types as Activity 05), `QuotaId`, `LegalHold`.
   - Enforce `HasUniquePermissions` / item-level ACLs on every upload, download, preview, move, copy, rename, and delete.

---

## Task 2: Upload Security (Blacklist, MIME Check, Malware Hook, Quotas)

Execute BEFORE writing any `FileChunks` to the database:
1. **Extension Blacklist (`LL-08`):** Check global + site-level blocked extensions (e.g., `.exe`, `.dll`, `.bat`, `.cmd`, `.ps1`, `.vbs`, `.scr`, `.msi`, plus admin-configured list). Reject immediately with `400 Bad Request` (`BLOCKED_FILE_EXTENSION`).
2. **Magic-Bytes & MIME Verification:** Inspect initial stream header bytes (`FileSignatures`) rather than trusting `Content-Type` or extension blindly.
3. **Quota Pre-Check (`LL-10`):** Reject with `413`/`422` (`QUOTA_EXCEEDED`) if `SizeBytes` exceeds `MaxFileSizeBytes`, `MaxFileCount`, or `MaxStorageBytes`.
4. **Malware Scan Hook (`IMalwareScanner`) & Docker ClamAV Service:**
   - Implement `ClamAvTcpScanner` (ClamAV `INSTREAM` protocol over `private_backend` Docker network) and a configurable `NoOpPolicyScanner` (only when deployment policy explicitly sets `MalwareScan:Enabled=false`).
   - Add the `clamav` service (`profiles: ["av"]`) on `private_backend` in `docker/docker-compose.yml` with healthcheck and persistent signature cache volume.
   - Quarantine/reject infected uploads before marking the version active; log audit event.
5. **Streaming Chunk Persistence:** Write directly to `IBlobChunkStore` in 2 MB chunks while computing SHA-256 on the fly.

---

## Task 3: Learning-System Video Streaming With DB Limits & Lazy-Download Fallback (`LL-14`, `TR-09`)

Build `IMediaStreamingService` and `/api/v1/sites/{siteId}/libraries/{libId}/items/{itemId}/stream`:

1. **DB-Aware Streaming Rules:**
   - Configurable thresholds (`Media:MaxInlineStreamFileSizeBytes` e.g. `524288000` / 500 MB, `Media:MaxStreamSliceBytes` e.g. `4194304` / 4 MB per range response).
   - Check item authorization + `Published` vs. `?preview=true` permission before serving bytes.
2. **HTTP Range Streaming (`206 Partial Content`):**
   - Parse `Range: bytes=start-end` header; clamp slice to `MaxStreamSliceBytes` to protect DB connection pools and RAM.
   - Stream only matching `FileChunks` rows via `IBlobChunkStore.ReadRangeAsync`, returning `Accept-Ranges: bytes`, `Content-Range`, `ETag`, and `Cache-Control: private, max-age=...`.
3. **Supported Browser Codecs vs. Lazy Download Fallback:**
   - Browser-playable formats (`video/mp4` H.264/AAC, `video/webm` VP8/VP9/AV1) advertise `canStreamInline: true` in media metadata DTO.
   - If the codec is unsupported (e.g., `.avi`, `.mov` ProRes, `.mkv` HEVC) OR `SizeBytes > MaxInlineStreamFileSizeBytes` OR DB streaming load exceeds policy threshold:
     - Metadata DTO returns `streamMode: "LazyDownloadFallback"` with `fallbackReason` and `downloadUrl`.
     - Download endpoint (`/download`) streams chunked BLOBs cleanly with `Content-Disposition: attachment` instead of buffering or failing.
4. **Captions, Thumbnails & Playback State:**
   - Store VTT/SRT captions (`MediaCaptions`), thumbnail BLOB references, duration/resolution metadata, and per-user `VideoPlaybackProgress` (`PositionSeconds`, `Completed`) in DB tables (supporting LMS/training progress tracking!).
   - Define `IMediaTranscoder` interface (optional `FfmpegMediaWorker`, disabled by default; when enabled in worker/sandbox, generates thumbnails/MP4/HLS assets stored back in DB `FileChunks`).

---

## Task 4: WebDAV or Explorer-Compatible Desktop Access (`LL-07`)

Implement `/webdav/sites/{siteSlug}/libraries/{libSlug}/...` (or pluggable WebDAV middleware + Explorer helper):
1. **Authentication for Windows Explorer (`AA-02`, `LL-07`):**
   - Windows Explorer Mini-Redirector cannot handle OIDC/Entra browser redirects. Support **HTTPS Basic/Bearer using scoped Personal Access Tokens (PATs)** generated from the user's profile (`WebDAV:ReadWrite` scope, revocable, expiring).
2. **Supported Operations:** `OPTIONS`, `PROPFIND` (directory listing filtered strictly by `Published` vs. editable permissions), `GET`, `HEAD`, `PUT` (runs through extension blacklist, AV scan, quota check, creates new version), `DELETE`, `MKCOL`, `MOVE`, `COPY`, `LOCK`/`UNLOCK` (DB-persisted short-lived edit locks).
3. **No Disk Storage:** All WebDAV reads/writes operate directly against virtual DB paths and `IBlobChunkStore`.

---

## Verification Gate (Must Pass Before Activity 07)

- [ ] Uploading `.exe` or EICAR test signature (verified against the Compose `clamav` container or scanner mock) is rejected before storing chunks.
- [ ] Uploading a file and issuing `Range: bytes=2097152-3145727` returns `206 Partial Content` with exact bytes, `Content-Range`, and bounded memory usage.
- [ ] Video exceeding `MaxInlineStreamFileSizeBytes` or with unsupported codec returns `streamMode = "LazyDownloadFallback"` and downloads cleanly via `/download`.
- [ ] Library draft upload keeps existing `Published` binary intact until published; `Read` user gets old version unless authorized for preview.
- [ ] WebDAV `PROPFIND` + `PUT` + `GET` succeeds with valid PAT over HTTPS, rejects invalid/revoked PAT, and respects library permissions.
