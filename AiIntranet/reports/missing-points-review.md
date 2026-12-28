# Activity 04 Missing Points and Incorrect Implementations Review

**Review scope:** Requirements `ST-01`-`ST-09`, `AD-01`, `AD-05`, `AD-07`-`AD-09`, `LL-10`, `SP-04`, HTTPS/TLS, settings, and versioning.

**Overall status:** Partial implementation. Several domain entities, stores, middleware, services, and APIs exist, but important workflows are not complete or not consistently enforced.

## 1. AAM and HTTPS

### Critical

- HTTPS is not enforced by the ASP.NET application. The web container listens only on `http://+:8080`.
- Production HTTPS is delegated to Caddy, but direct backend access and HTTP health/backend traffic remain possible.
- `UseHttpsRedirection()` and HSTS are not configured.
- Caddy configuration does not explicitly document or enforce TLS version and cipher policy.
- AAM activation does not validate that an HTTPS endpoint or certificate is working.
- AAM activation validates host syntax and port, but it does not validate `TlsThumbprintOrPolicy` or allowed-auth-context compatibility.
- No AAM update endpoint exists. The API supports add and deactivate, but not update.

### Wrong implementation

- [AamHostValidationMiddleware.cs](/c:/ws/AiIntranet/src/Intranet.Web/Middleware/AamHostValidationMiddleware.cs) treats configured bootstrap hosts as always valid.
- `localhost`, `127.0.0.1`, and `::1` therefore bypass AAM validation even after setup.
- The unconfigured-host verification gate should reject bootstrap hosts unless they are intentionally active AAM mappings.

### Required corrections

- Require HTTPS in production.
- Add HTTP-to-HTTPS redirection and HSTS.
- Define minimum TLS version and explicit certificate validation policy.
- Remove blanket bootstrap-host bypass after setup.
- Add AAM create, update, activate, and deactivate operations with audit logs.
- Validate TLS thumbprints/policies and authentication context compatibility before activation.

## 2. Portable templates

### Critical

- [TemplateService.cs](/c:/ws/AiIntranet/src/Intranet.Infrastructure/Templates/TemplateService.cs) exports only basic site metadata.
- `IncludeContent` is stored in the manifest but is not used to include or exclude content.
- The archive does not include:
  - Subsites
  - List definitions
  - Field schemas
  - Views
  - Validation rules
  - Library metadata
  - Custom apps
  - Skill Markdown documents
  - List rows
  - Library files
  - `FileChunks`
  - ACLs
  - Quotas
  - Retention policies
- Restore only creates a new site and does not restore lists, libraries, apps, permissions, quotas, skills, or content.
- Secret removal is based on a static `excluded-secrets.json`; the implementation does not scan and strip actual exported metadata.

### Required corrections

- Produce complete schema and content packages.
- Include a complete manifest and independently verify archive integrity and signature.
- Restore lists, libraries, views, fields, apps, skills, ACLs, quotas, and content transactionally.
- Apply restored target-site quotas and database settings.
- Verify target permissions and approved-template status before restore.
- Add tests for include-content and exclude-content exports.

## 3. Site, subsite, list, and library settings

### Site settings missing

No settings API or UI exists for:

- Title and description
- Default and enabled locales
- CORS allowed origins
- Public published-read access
- Enabled/active state
- Content database placement
- Site quota
- Navigation/home-page configuration
- Retention and backup policy
- Deactivate, archive, or delete site

The [SiteCollection](/c:/ws/AiIntranet/src/Intranet.Domain/Entities/SiteCollection.cs) is not mutable through store operations, and [ISiteCollectionStore](/c:/ws/AiIntranet/src/Intranet.Application/Abstractions/ISiteCollectionStore.cs) has no update/delete method.

### Subsite settings missing

No settings API or UI exists for:

- Title or slug
- Parent subsite
- Permission inheritance
- Independent permissions
- Description/navigation
- Retention/quota settings
- Deactivate, archive, or delete subsite

[ISubsiteStore](/c:/ws/AiIntranet/src/Intranet.Application/Abstractions/ISubsiteStore.cs) supports only listing and creation.

### List settings missing

No dedicated settings workflow exists for:

- Name and URL key
- Description
- Field schema editing
- Required fields and defaults
- Validation and uniqueness rules
- Views and default view
- Versioning and approval behavior
- Item permissions
- Retention and legal hold
- Item count, storage, and version quotas
- Content database placement
- Enable, archive, delete, export, or import

The UI is display-only for column settings in [collection.js](/c:/ws/AiIntranet/src/Intranet.Web/wwwroot/app/collection.js).

[ListDefinition](/c:/ws/AiIntranet/src/Intranet.Domain/Entities/ListDefinition.cs) has no settings for retention, quotas, version retention, or approval workflow.

### Dynamic list table creation gap (`LL-01`)

- Lists are not consistently created/visible as separate readable per-list tables in the DB.
- [SiteEndpoints.cs](/c:/ws/AiIntranet/src/Intranet.Web/Cms/SiteEndpoints.cs) and [DynamicListMigrationService.cs](/c:/ws/AiIntranet/src/Intranet.Data/DynamicListMigrationService.cs) generate opaque GUID-based table/column names (`list_<guid>`, `f_<fieldId>`) only during initial `CreateAsync`.
- There is no `ALTER TABLE` / schema-update migration to add, modify, or drop columns after list creation.
- Libraries (`CreateLibraryAsync`) do not create separate tables at all; custom metadata is stored only inside `LibraryFileVersions.CustomMetadataJson`.
- Needs verification across all 4 DB providers (`SQLite`, `PostgreSQL`, `SQL Server`, `MySQL`) that every created list produces its dedicated table and stays synchronized with `ListItems` / `ListItemVersions`.

### Library settings missing

No dedicated settings workflow exists for:

- Name and URL key
- Description
- Field schema editing
- Folder/WebDAV behavior
- Allowed and blocked extensions
- Maximum file size
- Maximum file count and storage
- Version retention and maximum versions
- Required metadata
- Legal hold
- Library permissions
- Publishing and approval workflow
- Enable, archive, delete, export, or import

[LibraryDefinition](/c:/ws/AiIntranet/src/Intranet.Domain/Entities/LibraryDefinition.cs) contains only identity, database, name, slug, and fields.

[ILibraryStore](/c:/ws/AiIntranet/src/Intranet.Application/Abstractions/ILibraryStore.cs) has no update/delete/archive operation for the library definition.

### Wrong UI behavior

- The generic edit flow in [workspace.js](/c:/ws/AiIntranet/src/Intranet.Web/wwwroot/app/workspace.js) sends `PUT` operations for site/list/library objects, but no matching update endpoints exist.
- There are no Settings buttons for sites, subsites, lists, or libraries.
- Site creation omits locale/public-read settings from the UI.
- Subsite creation exposes inheritance but no post-creation settings or ACL editor.
- List/library creation exposes fields but no quota, retention, version, approval, or permission settings.
- The “Column settings” disclosure cannot modify the schema.

### Required corrections

Add:

- `PUT / DELETE` operations for sites
- `PUT / DELETE` operations for subsites
- `PUT / DELETE` operations for lists
- `PUT / DELETE` operations for libraries
- Settings UI panels
- Mutation methods in stores
- Permission checks and audit entries for every settings change

## 4. Skill governance

### Critical

- Site creation [directly publishes seeded default skills](/c:/ws/AiIntranet/src/Intranet.Data/SiteCollectionStore.cs:117), bypassing draft and approval governance.
- Subsite creation seeds drafts, but there is no complete existing-skill editing workflow.
- `SaveDraftAsync` does not update a known existing skill record; it saves the supplied object.
- The API [creates a new skill](/c:/ws/AiIntranet/src/Intranet.Web/Program.cs:1414) instead of locating and updating an existing one.
- Standard WebDAV/WebDAV upload protection is not sufficient for every governed skill path.

### Required corrections

- Load and edit existing skill records.
- Set drafts to `PendingApproval`.
- Expose only `PublishedMarkdown` to AI live-context delivery.
- Require Global Admin approval for Global Technical/Security skills.
- Require approval for every site/subsite skill publication.
- Prevent direct filesystem/WebDAV overwrite of governed records.

## 5. Quotas

### Critical

- Quota enforcement is wired only for library uploads.
- List item creation has no quota check.
- List version creation has no quota check.
- Library version creation is not consistently quota-checked.
- Item count, file count, storage, file size, and version count limits are not enforced as one atomic policy.
- Warning-threshold status and payload are not used consistently.

### Wrong implementation

- [QuotaEnforcementService.cs](/c:/ws/AiIntranet/src/Intranet.Security/QuotaEnforcementService.cs) has no race-safe reservation or concurrent-usage protection.
- `GetUsageAsync` and count methods are separate queries and can become stale before the write.
- The service checks usage but does not enforce all operations with the same resource and transaction.

### Required corrections

- Enforce list item creation before write.
- Enforce list version creation before write.
- Enforce library upload, replacement, and version creation.
- Add atomic quota reservation/usage updates.
- Preserve `QUOTA_EXCEEDED`, quota headers, and 413/422 behavior in all quota paths.

## 6. Retention and legal hold

### Critical

- Retention targets are not inherited from Site/List/Library/ContentType settings.
- `AgeDays` is never processed.
- No service permanently purges, soft-deletes, or archives objects based on policy.
- No scheduled retention worker exists.
- A policy can only be matched approximately by exact resource ID.
- List deletion is not implemented with the same legal-hold protection as library deletion.

### Wrong implementation

- [RetentionPolicyService.cs](/c:/ws/AiIntranet/src/Intranet.Security/RetentionPolicyService.cs) is a deletion guard, not a retention engine.
- It does not distinguish the target type or hierarchy.
- It audits only exact-resource policy matches.
- Library items may have a `LegalHold` field, but this field is not connected to a complete target-policy service.

### Required corrections

- Implement hierarchy and ContentType policy resolution.
- Implement age calculation from create time or last modification.
- Implement soft-delete, purge, and archive actions.
- Block both user deletion and retention purge for active legal holds.
- Emit audit records for every hold and purge decision.

## 7. Versioning

### Backend that exists

- Lists support draft, review, scheduled, published, major, and minor versions.
- Publishing advances the published major version.
- Restore and compare services exist for list items.
- Libraries calculate major/minor versions for file replacements.

### Missing version UI

- No list or library version-history view exists.
- No restore action exists in the UI.
- No compare action exists in the UI.
- The UI only displays current `major.minor`.
- It does not list historical versions.
- It does not expose published/draft version selection.

### Missing version APIs

- Library versions have no history endpoint.
- Library versions have no compare or restore endpoint.
- List version history is not exposed by a dedicated API.
- No API exposes library published/draft version details in a consistent history form.

### Incorrect version behavior

- Publishing a library item can replace status and version values differently from list publication semantics.
- Library draft replacement behavior is not configurable.
- Restore creates a draft at list level but may not validate field uniqueness or field values consistently.
- Scheduled publication and restore lack adequate UI and test coverage.
- Template export does not preserve list or library version history.
- Template restore does not restore versions or published state.
- Backup export preserves raw tables, but restore is not implemented or validated.
- `MaxVersionCount` is not enforced across every draft, review, replacement, restore, or publication operation.

### Required corrections

- Add list version-history and library version-history APIs.
- Add compare and restore actions for both lists and libraries.
- Add settings for major/minor behavior and version retention.
- Enforce maximum version counts synchronously.
- Preserve versions and status in templates.
- Verify version references during backup restore.

## 8. Backup and restore

### Critical

- [DatabaseBackupService.cs](/c:/ws/AiIntranet/src/Intranet.Infrastructure/Backups/DatabaseBackupService.cs) creates snapshots but there is no restore implementation.
- The snapshot buffers the **entire** database (including `FileChunks`) in a `MemoryStream`, risking `OutOfMemoryException` on large databases.
- The archive is a plain, unencrypted ZIP containing unencrypted `VaultFallbackSecrets` JSON (`SP-04`, `SA-03`).
- Automated backup scheduling, retention/pruning, off-instance copies, and RPO/RTO targets are missing.
- The snapshot can omit the default content database.
- Snapshot data has no signed manifest or archive checksum after package creation.
- Restore approval workflow, validation, ACL reconstruction, data-protection-key verification, and cross-database consistency checks are missing.
- There is no documented restore test or recovery runbook.

### Required corrections

- Stream snapshots directly to encrypted storage (e.g., AES-256-GCM with Vault-managed key) instead of buffering in `MemoryStream`, and protect/exclude raw `VaultFallbackSecrets`.
- Add scheduled backups (`BackupJob`), retention policies, off-instance replication, and documented RPO/RTO targets.
- Implement restore approval workflow and restore into approved target databases.
- Validate schema versions and table/row integrity.
- Use signed manifests and checksums.
- Add restore validation tests and a documented recovery procedure.

## 9. Public access and routing

- `AllowPublicPublishedRead` is stored but never enforced.
- Site resolution requires an authenticated identity before unknown-site handling.
- Public published pages and content will not work anonymously.
- Unknown site and unapproved host behavior must be checked separately to avoid leaking existence or leaking host configuration.

## 10. Antivirus availability policy

An administrator can now configure malware scanning and the explicit fail-open behavior for document uploads. The policy is exposed through:

- `GET /api/v1/admin/settings`
- `PUT /api/v1/admin/settings/malware`

The default behavior remains fail-closed. When the antivirus service is unavailable, uploads are rejected unless the administrator enables `AllowUploadWhenUnavailable`.

When fail-open is enabled:

- Extension, MIME/magic-byte, size, and quota checks still apply.
- Uploaded bytes are still written through the quarantine store before persistence.
- The policy decision is recorded as `MalwareScanUnavailable` with `AllowedByPolicy`.
- The deployment-level `MalwareScan:Enabled=false` policy remains a hard disable and does not require fail-open configuration.

## 11. Verification gaps

No tests cover:

- AAM rejection, canonical redirect, and HTTPS bypass
- Template export, manifest, secret removal, and restore
- Skill draft isolation and approval
- List and library settings updates
- List item and version quota enforcement
- Library quota enforcement
- Legal hold deletion and retention purge
- Backup export/restore consistency
- Version history, compare, and restore
- Public published-read access
- HTTPS redirects and TLS policy

## 12. Search, indexing, and ACL security

### Critical

- [DatabaseSearchIndexAdapter.cs](/c:/ws/AiIntranet/src/Intranet.Data/DatabaseSearchIndexAdapter.cs) executes `SELECT PayloadJson FROM SearchDocuments ORDER BY UpdatedUtc DESC` with no `WHERE` clause, loading the entire index into RAM.
- Line 44 (`document.AllowedPrincipals.Count == 0 || ...`) **fails open**, exposing documents with empty ACLs to any authenticated user.

### Missing

- No outbox-driven `SearchIndexJob` or manual index rebuild API (`RT-02`).
- No external `OpenSearch` or `Lucene.NET` adapter (`RT-01`); only the in-memory-filtering DB adapter exists.

## 13. Docker Compose, architecture stubs, and hygiene

### Critical

- [docker-compose.yml](/c:/ws/AiIntranet/docker/docker-compose.yml) runs `vault` with `command: ["server", "-dev"]` and `opensearch` with `DISABLE_SECURITY_PLUGIN: "true"`, and [docker-compose.prod.yml](/c:/ws/AiIntranet/docker/docker-compose.prod.yml) does not override either.
- The `worker` service in [docker-compose.yml](/c:/ws/AiIntranet/docker/docker-compose.yml) has no database connection string, `SECRETS_MASTER_KEY`, or volumes wired.

### Wrong or incomplete architecture

- [Intranet.Api/Class1.cs](/c:/ws/AiIntranet/src/Intranet.Api/Class1.cs) and [Intranet.Sandbox/Program.cs](/c:/ws/AiIntranet/src/Intranet.Sandbox/Program.cs) are empty stubs. The [worker](../src/Intranet.Worker/WorkerServiceCollectionExtensions.cs) now runs both system jobs and user schedules in dedicated or in-process mode.
- [Program.cs](/c:/ws/AiIntranet/src/Intranet.Web/Program.cs) is a ~99 KB monolith hosting endpoints that belong in `Intranet.Api`.
- [LocalFileDatabaseConfigurationService.cs](/c:/ws/AiIntranet/src/Intranet.Data/LocalFileDatabaseConfigurationService.cs) stores `database-config.json` and `bootstrap-keys/` on local disk, and [Program.cs](/c:/ws/AiIntranet/src/Intranet.Web/Program.cs) keeps a no-op `SimpleXmlDecryptor` returning raw XML unchanged.
- `temp/admin_body.json`, `temp/login_body.json`, and `temp/setup_body.json` remain in the repository root and should be removed/gitignored.

## 14. Secrets, credential rotation, AI, and outbound connectors

### High priority bugs

- **Amazon Bedrock auth (`CN-01`):** [AiModelGateway.cs](/c:/ws/AiIntranet/src/Intranet.Infrastructure/Ai/AiModelGateway.cs) attaches `Authorization: Bearer {apiKey}` for Bedrock Converse instead of AWS SigV4 signing.
- **Credential rotation rollback (`SA-02`):** [CredentialRotationService.cs](/c:/ws/AiIntranet/src/Intranet.Infrastructure/Secrets/CredentialRotationService.cs) sets `Status = Failed` on error without rolling back `ActiveSlot`/secret pointers or running a post-cutover connectivity check. [DatabaseCredentialRotator.cs](/c:/ws/AiIntranet/src/Intranet.Providers/DatabaseCredentialRotator.cs) does not guard against null/empty secret strings before opening the admin connection.
- **Duplicated Offline Mockup SDK (`AI-09`):** [OfflineMockupExporter.cs](/c:/ws/AiIntranet/src/Intranet.Infrastructure/Ai/OfflineMockupExporter.cs) aliases `libraries: collection` to the same `rows` array as `lists`, while [sandbox.js](/c:/ws/AiIntranet/src/Intranet.Web/wwwroot/app/sandbox.js) holds a second diverging copy with no `libraries` API.
- **Fragile AI app validation:** [GeneratedAppValidator.cs](/c:/ws/AiIntranet/src/Intranet.Infrastructure/Ai/GeneratedAppValidator.cs) uses regex patterns easily bypassed via bracket notation (`document['cookie']`). Runtime `<iframe sandbox="allow-scripts">` isolation in [AppFrame.cs](/c:/ws/AiIntranet/src/Intranet.Web/Cms/AppFrame.cs) and [sandbox.js](/c:/ws/AiIntranet/src/Intranet.Web/wwwroot/app/sandbox.js) is properly configured without `allow-same-origin`.

### Missing features

- **Outbound OData & GraphQL clients (`CN-02`):** [OutboundConnectorClient.cs](/c:/ws/AiIntranet/src/Intranet.Infrastructure/Connectors/OutboundConnectorClient.cs) is only a 21-line raw JSON sender (no OData `$select`/`$filter`/`@odata.nextLink`, no GraphQL query client, no field mapping, no retry/backoff, no auth injection).
- **AI tool-calling, Plan/Confirm & Markdown sync (`AI-05`, `AI-06`, `AI-08`):** `/ai/chat` only proxies text completions with no API/job tool execution, no confirmation workflow, and no automatic `app-reference.md` / `app-context.md` sync. The iframe bridge in [sandbox.js](/c:/ws/AiIntranet/src/Intranet.Web/wwwroot/app/sandbox.js) only permits `lists.read` and `libraries.read` (no writes).

## 15. WebDAV, email, media, auth, and platform gaps

- **WebDAV (`LL-07`):** [WebDavEndpointExtensions.cs](/c:/ws/AiIntranet/src/Intranet.Web/WebDav/WebDavEndpointExtensions.cs) omits `OPTIONS`, `LOCK`, and `UNLOCK` despite `LibraryLocks` existing in migrations, breaking Windows Explorer mounting/editing.
- **Inbound email-to-list (`SMTP-06`–`SMTP-16`):** No IMAP polling worker, no inbound mail-gateway endpoint, no MIME attachment parsing/quarantine, no `Message-ID` deduplication, no per-list routing/column mapping, and no `In-Reply-To`/`References` reply threading.
- **Media metadata & transcoding (`LL-14`, `TR-09`):** `MediaCaptions` and `VideoPlaybackProgress` tables exist in migrations, but no REST endpoints or `IMediaTranscoder` implementation exist.
- **SAML 2.0 (`AA-02`):** OIDC, OAuth, and LDAP exist, but no SAML 2.0 handler is implemented.
- **Swagger permission filtering (`API-02`):** No `IDocumentFilter` strips unauthorized endpoints per caller, and all three env documents (`development`, `test`, `production`) are exposed once authenticated as `GlobalAdmin`/`Developer`.
- **SignalR backplane (`RT-03`):** No Redis or DB-polling backplane is configured for multi-replica scale-out.
- **Scheduled jobs (`RT-04`, `RT-05`)**. [Business schedules](../src/Intranet.Worker/JobScheduler.cs) support cron, interval and one-time jobs. [SystemJobsHostedService.cs](../src/Intranet.Worker/SystemJobsHostedService.cs) still lacks separate retention, search indexing and backup jobs.
- **Template UI wiring (`ST-09`, `LL-11`–`LL-13`):** [portal-views.js](/c:/ws/AiIntranet/src/Intranet.Web/wwwroot/app/portal-views.js) states template provisioning/editing is not connected yet; interactive Wiki/Blog/Calendar/Discussion/Whiteboard/Tasks/Projects views and APIs (comments, subscriptions, reactions, moderation, recurrence, attendees, whiteboard snapshots) are missing.

## 16. Missing REST API endpoints and query behavior

### Missing admin & governance endpoints

- **Users, roles & global groups (`AA-04`, `AD-01`):** No `GET`/`PUT`/`PATCH` `/api/v1/admin/users` (list, activate/deactivate, assign/revoke roles), no `/api/v1/admin/roles`, and no general `POST /api/v1/admin/groups` (only `OrgUnit` via `/api/v1/admin/departments`).
- **Cross-site grants (`XS-01`–`XS-04`):** Zero `/api/v1/admin/cross-site-grants` endpoints exist to request, approve, list, or revoke grants even though the store and service exist.
- **Audit logs (`AD-06`, `API-06`):** No `GET /api/v1/admin/audits` or export endpoint.
- **Managed DB accounts (`SA-02`):** Only `POST /api/v1/admin/vault/accounts/{id}/rotate` exists; no `GET`/`POST`/`PUT` `/api/v1/admin/vault/accounts`.
- **Quotas, retention & content DBs (`ST-04`, `LL-10`, `AD-07`):** Missing `GET` quota usage/warnings, `GET`/`PUT`/`DELETE` retention policies & legal-hold listing/toggles, and `PUT`/`DELETE` content database capacity/placement management.
- **Scheduled jobs and connectors (`RT-04`, `RT-05`, `CN-02`, `CN-03`)**. Site, subsite, published app and admin [job endpoints](../src/Intranet.Web/Jobs/JobEndpoints.cs) are available. The site connectors API remains outstanding.
- **AI quotas & global skills (`AD-03`, `AD-05`, `AI-03`):** Missing group-level AI quota endpoints, `GET` quota listing, pending skill-approval queue, and global org-wide skill CRUD.

### Missing content, library & query behavior

- **List/library lifecycle (`API-01`, `LL-02`, `LL-03`):** Missing `.../bulk` (with partial-success DTO), `.../export?format=csv|json`, list item `DELETE`/`unpublish`/`archive`, library `unpublish`/`archive`, REST library `move`/`copy`/`rename`/folder/lock endpoints (currently WebDAV-only), `GET /api/v1/templates`, and `DELETE /api/v1/templates/{id}`.
- **Query/pagination contract (`API-04`):** [ContentEndpoints.cs](/c:/ws/AiIntranet/src/Intranet.Web/Cms/ContentEndpoints.cs) loads all list item versions into RAM and returns a raw JSON array instead of the standard pagination envelope (`items`, `page`, `pageSize`, `totalCount`, `hasMore`, `locale`, `correlationId`). [Program.cs](/c:/ws/AiIntranet/src/Intranet.Web/Program.cs) blocks filtering/sorting when `preview=true`, and `?q=`/`?viewId=`/`?groupBy=`/`?fields=`/`?locale=` are missing on list queries.
- **Filter escaping & operators:** [DapperListQueryBuilder.cs](/c:/ws/AiIntranet/src/Intranet.Data/DapperListQueryBuilder.cs) does not escape `%`/`_` in `LIKE` `contains` filters and omits `startsWith`, `in`, `between`, and `isEmpty`.

## 17. Additional test suite gaps

- [tests/Intranet.Tests.Integration/UnitTest1.cs](/c:/ws/AiIntranet/tests/Intranet.Tests.Integration/UnitTest1.cs) and [tests/Intranet.Tests.E2E/UnitTest1.cs](/c:/ws/AiIntranet/tests/Intranet.Tests.E2E/UnitTest1.cs) are empty placeholders.
- No 4-DB Testcontainer matrix (`SQLite`, `PostgreSQL`, `SQL Server`, `MySQL`), no DB portability mount test, no credential-rotation rollback/grace test, no SSRF/draft-leak/iframe-isolation suite, and no Playwright responsive/200%-zoom/`file://` mockup E2E tests.

## Recommended implementation priority

1. **P0 (Security & Data Safety):** Fix `DatabaseSearchIndexAdapter` fail-open ACL, remove `vault -dev` and `DISABLE_SECURITY_PLUGIN: "true"` from base/prod Compose, encrypt/stream backups (protecting `VaultFallbackSecrets`), add rollback + connectivity check to `CredentialRotationService`, remove `temp/`, and enforce HTTPS/HSTS + fix AAM bootstrap-host bypass.
2. **P1 (Core Architecture & Existing Gaps):** Complete settings APIs/UI for sites, subsites, lists, and libraries, implement `OPTIONS`/`LOCK`/`UNLOCK` in WebDAV, implement AWS SigV4 for Bedrock, standardize list pagination envelopes + escape `LIKE` wildcards, add quota checks to all list/library version ops, fix skill approval & duplicated offline mockup SDK.
3. **P2 (Missing Capabilities & Tests):** Implement missing admin/governance REST endpoints (`users`, `roles`, `cross-site-grants`, `audits`, `vault/accounts`, `connectors`, `group AI quotas`, `bulk`, `export`, `versions`), inbound email-to-list, OData/GraphQL outbound adapters, retention scheduling, template export/restore + interactive template UIs, AI tool-calling + Markdown sync, media captions/progress/transcoding, SAML 2.0, backup restore approval/verification, and real Integration + E2E tests.
