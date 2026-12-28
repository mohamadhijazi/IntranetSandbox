# Activity 12: Comprehensive Verification, Security Audit & Release Acceptance

**Requirements Covered:** `SP-01`–`SP-05`, `TC-09`, `Section 16 (Acceptance Principles)`, `td-15`  
**Prerequisites:** Activities 01–11 passing.

---

## Goal
Validate the entire platform across unit, multi-database integration, security/penetration, performance, operational resilience, and responsive browser E2E layers before declaring release readiness.

---

## Task 1: Unit & Multi-Provider Database Suite (`Intranet.Tests.Unit`, `Intranet.Tests.Integration`)

1. **Architecture & Purity:** Re-run `ArchitectureTests` confirming zero forbidden dependencies in `Intranet.Domain` and zero Node.js/npm/HotChocolate/OData-server artifacts in the repo.
2. **4-Provider Matrix Tests (`PF-03`, `TC-02`):**
   - Run the shared integration test suite (`Site`, `DynamicList` 15+ fields, `BatchedLookup`, `Draft/Publish/Preview`, `FileChunks`, `Backup/Restore`) against:
     * SQLite (in-process WAL + concurrent write gate)
     * PostgreSQL (Docker Testcontainer)
     * SQL Server (Docker Testcontainer)
     * MySQL (Docker Testcontainer)
3. **Database Portability Test (`PF-04`):**
   - Populate sites, lists, draft+published items, chunked video files, templates, DataProtection keys, and custom apps in Instance A; shut down Instance A; mount the exact same DB onto clean Instance B; verify auth cookies decrypt, sites load, and zero local disk files are needed.

---

## Task 2: Mandatory Security Verification Suite (`td-7`, `td-15`, `Section 16`)

Automate tests proving every security boundary holds:
1. **Authentication & Deactivation (`AA-01`, `AA-04`):** Unauthenticated calls to `/api/v1/sites`, `/webdav/...`, `/hubs/intranet`, and `/sites/...` fail (`401`); deactivated user fails immediately.
2. **Authorization & Broken Inheritance (`AA-06`, `AA-07`):** `Read` user gets `403` on mutations, template export with secrets, and admin routes; `Service Super Access` cannot cross site boundaries without `CrossSiteGrant`.
3. **Draft vs. Published Isolation (`LL-03`):** `Read` user never receives `Draft`/`In Review` items via list API, search results, `versions` endpoint, or `?preview=true`.
4. **Cross-Site Revocation (`XS-04`):** Immediately after admin revokes `CrossSiteGrant`, subsequent lookup hydration, API read, and job run fail with `403`.
5. **SQL Identifier & Value Injection (`AP-04`, `TR-02`):** Malicious column/table/sort/filter payloads are rejected cleanly without SQL syntax errors.
6. **File & Mail Security (`LL-08`, `SMTP-07`, `SMTP-09`, `SP-01`):** Blocked extensions, malware EICAR test signatures, email header injection (`\r\nBcc:`), and `<script>` XSS payloads in rich text/inbound emails are rejected or neutralized.
7. **SSRF & Secret Masking (`CN-03`, `SA-03`, `SP-03`, `SP-05`):** Outbound connectors/webhooks reject private/loopback/metadata IPs (`169.254.169.254`, `127.0.0.1`); logs, audit records, template downloads, Swagger specs, and `500` error responses contain zero passwords, tokens, connection strings, or stack traces.
8. **AI App Sandbox Isolation (`AI-04`, `AI-07`):** Custom app iframe runs without `allow-same-origin` and cannot access host cookies/DOM/`localStorage`.
9. **DB Credential Rotation & Least Privilege (`SA-02`):** Rotating a database-managed account succeeds across active queries (zero dropped requests during grace window), blocks connections using the old credential once grace expires, denies non-admin rotation attempts (`403`), and never leaks secrets into `AuditLogs` or `ErrorRecords`.
10. **Bulk API & Complete Audit Trail (`API-04`, `API-06`):** Bulk operations return accurate per-resource outcomes and partial success; audit records exist for successful, denied, and failed API operations with no request bodies or secret values in audit metadata.

---

## Task 3: End-to-End Browser & Operations Suite (`Intranet.Tests.E2E`)

Using Playwright (.NET `Microsoft.Playwright` — no Node.js required!):
1. **End-User Functional Navigation, Filtering & Collaboration (`PF-05`, `ST-01`–`ST-09`, `LL-02`–`LL-14`):**
   - Navigate Home -> Site -> Subsite -> List -> Library via sidebar & breadcrumbs; reload deep-linked filter URLs and verify browser Back/Forward state preservation.
   - Filter list items by keyword, column filter builder (`choice`, `lookup`, `people`, `date range`, `publish status`), sort, group-by, save a custom view, perform bulk publish & CSV export, preview a draft, and restore an earlier version.
   - Navigate library folders, filter by extension/author, upload/preview/move/copy/rename files, share/break permissions, and open the WebDAV Explorer helper.
2. **Responsive & 200% Zoom Check (`PF-05`, `NFR-01`):** Verify login, site navigation, list filtering/CRUD, document upload, search, chat, and admin tables at `1440x900`, `768x1024`, `375x812`, and `200%` zoom with zero horizontal overflow breaking primary workflows and zero console/CSP errors.
3. **Video Streaming & Fallback (`LL-14`, `TR-09`):** Verify seeking MP4 playback triggers `206 Partial Content` and oversized/unsupported media triggers the lazy-download fallback UI.
4. **Offline Mockup Export (`AI-09`):** Download exported `.html` from AI App Builder, open directly from local `file://` URI in Playwright, create/edit records, reload page, and confirm `localStorage` persistence with zero network requests.
5. **Docker & Production Operations (`td-11`, `td-15`, `TC-09`, `TR-10`):**
   - Run `docker compose -f docker/docker-compose.yml -f docker/docker-compose.prod.yml build --no-cache` and boot the full stack (`reverse-proxy`, `web`, selected DB, `vault`, `search`, `av`, and optional `scaleout`/`sandbox` profiles).
   - Verify non-root execution (`id -u` == `10001`), `/health/live` & `/health/ready` passing, zero Node.js binaries inside images, zero exposed host ports for DB/Search/Vault/ClamAV/Worker/Sandbox (`TC-09`, `TR-10`), and full container restart recovery of queued jobs, mail, webhooks, and `DataProtection` cookies.

---

## Final Release Acceptance Sign-Off

Release gate rule: A release is approved only when every required suite is executed and has zero failures. Required tests must not be omitted or silently retried away. A skipped test is permitted only with a named approver, exact test identifier, documented environment/dependency blocker, and an accepted follow-up issue; skipped tests are excluded from the “pass” count and do not count as approval evidence. Capture pass/fail/skip counts, the exact commands, environment/provider matrix, and artifact links in the release report.

- [ ] **Security (`Section 16`):** All auth, broken ACL, draft isolation, DB credential rotation & least-privilege, SSRF, XSS sandbox, secret masking, and cross-site audit tests pass.
- [ ] **Content & Functional UX (`Section 16`):** End-user site/subsite/list/library navigation, rich data filtering/sorting/grouping/saved views, all 15+ field types, batched `.NET` lookups, major/minor draft/publish/preview versioning, chunked DB files, video range + fallback, and template export/import pass across supported databases.
- [ ] **AI (`Section 16`):** All 8 provider connectors, usage quotas, skill governance, sandboxed AI apps, synchronized Markdown docs, and single-file `localStorage` mockup export pass.
- [ ] **Operations (`Section 16`):** Zero-Node Docker images (`web`, optional `worker`, `sandbox`) and Compose profiles build and boot non-root with `InProcess` default workers, private network isolation, observable logs/metrics/DB error records, backup/restore verification, and clean `dotnet test` pass across Unit, Integration, and E2E suites.
