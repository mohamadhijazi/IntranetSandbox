# Activity 09: Permission-Trimmed Search, SignalR Realtime, Scheduled Jobs & Optional Sandbox

**Requirements Covered:** `RT-01`–`RT-06`, `TC-05`, `TR-07`, `TR-11`, `td-10`  
**Prerequisites:** Activity 08 passing.

---

## Goal
Implement indexed search with text extraction and strict permission/draft trimming, authorized SignalR realtime hubs, durable scheduled/cron jobs running in-process by default inside `Intranet.Web`, and the optional disabled-by-default `Intranet.Sandbox` isolated execution environment.

---

## Task 1: Permission-Trimmed Indexed Search (`RT-01`, `RT-02`)

1. Define `ISearchIndexAdapter` (`IndexDocumentAsync`, `DeleteDocumentAsync`, `SearchAsync`, `GetHealthAsync`) with two replaceable adapters:
   - `LuceneEmbeddedSearchAdapter` (DB-backed or rebuildable index directory persisted/restorable from DB outbox — default zero-external-infra profile).
   - `OpenSearchAdapter` (HTTP client to private OpenSearch/Elasticsearch container for large deployments).
2. **Text Extraction (`ITextExtractor`):** Extract plain text from PDF, DOCX, XLSX, PPTX, TXT, CSV, HTML, and Markdown library `FileChunks` streams without writing unencrypted temp files to mutable app paths (use memory/bounded streams).
3. **Indexing Triggers (`RT-02`):**
   - **Event-driven:** Consume `OutboxMessages` (`content.published`, `content.unpublished`, `content.deleted`, `media.updated`).
   - **Scheduled & Manual:** Admin trigger to rebuild site or global index; record status, document count, last run, and error records.
4. **Strict Permission & Draft Trimming:**
   - Index ACL tags (`AllowedPrincipals`, `SiteId`, `ListOrLibraryId`, `ItemId`, `PublishStatus`).
   - Standard search queries filter strictly to `PublishStatus == Published` AND intersect caller's principal IDs (`UserId` + expanded `GroupIds`). Never return `Draft`/`In Review` hits unless caller explicitly passes preview scope with `ViewDraftPreview` permission.

---

## Task 2: SignalR Realtime Hubs (`RT-03`)

Create `IntranetHub` at `/hubs/intranet`:
1. Authenticate via standard ASP.NET Core cookie/Bearer token (never query-string secrets in logs).
2. On `JoinSiteGroup(siteId)` / `JoinWhiteboard(boardId)` / `JoinList(listId)`, invoke `IPermissionEvaluator` synchronously — reject unauthorized joins (`HubException` without internal stack details).
3. Broadcast events: list item changes, publish notifications, whiteboard collaborative drawing ops (`LL-13`), job status updates, and AI chat streaming chunks.
4. Support optional Redis or DB-polling backplane configuration when running multiple `Intranet.Web` instances.

---

## Task 3: Durable Scheduled & Cron Jobs (`RT-04`, `RT-05`, `TC-05`, `TR-07`)

1. **Hosting Model:** Run `JobSchedulerHostedService` inside `Intranet.Web` (`Worker:Mode=InProcess`) by default to eliminate SQLite file locks; support `Worker:Mode=Dedicated` via `Intranet.Worker` using `JobLocks` table leases (`JobId`, `LockedByInstance`, `LeaseUntilUtc`).
2. **Built-in System Jobs:**
   - `ScheduledPublishJob`: promotes items/files whose `ScheduledPublishUtc <= UtcNow` from `Scheduled` to `Published` and emits `content.published` outbox events.
   - `CredentialRotationJob`: checks `DatabaseManagedAccounts` for due rotations (`NextRotationDueUtc <= UtcNow`) and revokes expired grace-period credentials (`GracePeriodUntilUtc <= UtcNow`) per `SA-02`.
   - `RetentionSweepJob`: evaluates `RetentionPolicies` respecting `LegalHold`.
   - `OutboxProcessorJob`, `MailDispatchJob`, `SearchIndexJob`.
3. **Business Cron Jobs (`RT-05`):**
   - Authorized site users create cron schedules (`Cronos` 5-field expressions) scoped strictly to their own site & permissions (`CreatedByUserId`, `SiteId`, `RunAsScope`).
   - Supported actions: `SendEmailNotification`, `CreateListItem`, `UpdateListItem`, `RunApprovedAiPrompt`.
   - Admin controls: enable, disable, pause, cancel (via `CancellationTokenSource` registry), retry failed runs, and inspect run history + dead-letter records.

---

## Task 4: Optional Isolated Sandbox (`RT-06`, `TR-11`)

1. Configuration toggle: `Sandbox:Enabled` (default **`false`**) changeable at runtime via admin settings without rebuilding or redeploying `Intranet.Web`.
2. When `Sandbox:Enabled == false`:
   - All normal platform features, AI chat/app generation, content APIs, and built-in cron jobs continue operating normally.
   - Any custom job explicitly flagged `RequiresSandbox = true` stays paused/unavailable unless an admin-approved fallback policy allows non-sandbox execution.
3. When `Sandbox:Enabled == true`:
   - Dispatch `RequiresSandbox` jobs to `Intranet.Sandbox` (isolated ephemeral container/process with CPU/memory limits, read-only rootfs, zero network egress unless allowlisted, zero implicit DB/Vault credentials — receiving only an explicitly scoped single-task payload/token).
4. **Docker Completion for Search, Scale-Out Worker & Sandbox:**
   - Finalize `docker/Dockerfile.worker`, `docker/Dockerfile.sandbox`, and Compose services `opensearch` (`profiles: ["search"]`), `worker` (`profiles: ["scaleout"]`), and `sandbox` (`profiles: ["sandbox"]`) on `private_backend` / `sandbox_isolated`.

---

## Verification Gate (Must Pass Before Activity 10)

- [ ] Search query as `Read` user never returns unauthorized items or unpublished `Draft` items; publishing an item makes it searchable via incremental outbox indexing.
- [ ] SignalR rejects `JoinList` / `JoinWhiteboard` calls for users lacking read permission on that resource.
- [ ] `ScheduledPublishJob` automatically promotes a `Scheduled` item at due time and emits `content.published` without duplicating runs across concurrent scheduler ticks.
- [ ] `CredentialRotationJob` rotates due DB-managed accounts cleanly and revokes expired previous credentials after grace expiry without disrupting active connections.
- [ ] Platform boots and passes all AI/job/API tests with `Sandbox:Enabled = false`; enabling `Sandbox:Enabled = true` routes `RequiresSandbox` jobs to `Intranet.Sandbox` with restricted environment.
- [ ] `docker compose --profile scaleout --profile sandbox --profile search build` succeeds, and containers start healthy on their respective isolated networks.
