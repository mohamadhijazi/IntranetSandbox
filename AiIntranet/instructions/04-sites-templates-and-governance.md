# Activity 04: Sites, Alternate Access Mappings, Templates, Markdown Skills & Governance

**Requirements Covered:** `ST-01`–`ST-09`, `AD-01`, `AD-05`, `AD-07`–`AD-09`, `LL-10`, `SP-04`  
**Prerequisites:** Activity 03 passing.

---

## Goal
Build site collections and subsites under `/sites/`, Content Database placement, Alternate Access Mappings (AAM), portable site/list/library template packages (with secrets stripped), hierarchical Markdown skill governance, retention/legal-hold rules, resource quotas, and backup/restore tooling.

---

## Task 1: Site Collections, Subsites & Content DB Placement (`ST-01`–`ST-04`)

1. Entities: `SiteCollection` (`Id`, `Slug`, `Title`, `Description`, `ContentDatabaseId`, `DefaultLocale`, `EnabledLocalesJson`, `CorsAllowedOriginsJson`, `AllowPublicPublishedRead`, `CreatedUtc`), `Subsite` (`Id`, `SiteCollectionId`, `ParentSubsiteId?`, `Slug`, `Title`, `InheritPermissions`).
2. Routing middleware / resolver for `/sites/{siteSlug}/...`:
   - Unknown site returns `404` (only after auth check so anonymous probing doesn't leak site existence — `AA-01`).
   - Creating a site collection lets an admin pick an existing active `ContentDatabaseId` or create/register a new Content Database (running DB migrations against the new Content DB via `IMigrationRunner`).
   - Creating a site automatically provisions the 4 default groups (`Read`, `Member`, `Owner`, `Service Super Access`), assigns the creator to `Owner`, and seeds default site Markdown skill files (`ST-07`).

---

## Task 2: Alternate Access Mappings (`AD-08`, `AD-09`)

1. Entity `AlternateAccessMapping` (`Id`, `Zone`: `Public | Internal | Intranet | Extranet | Custom`, `HostName`, `Port`, `Scheme`, `IsCanonical`, `RedirectToCanonical`, `TlsThumbprintOrPolicy`, `AllowedAuthContext`, `IsActive`).
2. Admin API & Middleware (`AamHostValidationMiddleware`):
   - Validate incoming `Host` header against active `AlternateAccessMappings` (reject unapproved host headers with `400`/`404` to prevent Host Header Injection).
   - Redirect non-canonical active hosts (`301`/`308`) to the canonical host if `RedirectToCanonical == true`.
   - Validation rules before activation: valid DNS hostname format, HTTPS required (`SP-02`), valid TLS/auth context compatibility, and audit log entry on every add/update/deactivate.

---

## Task 3: Markdown Technical & Business Skill Files (`ST-07`, `AD-05`, `AI-02`, `AI-03`)

1. Entity `SkillDocument`:
   - `Id`, `Scope` (`Global | SiteCollection | Subsite | App`), `SiteId?`, `SubsiteId?`, `AppId?`, `Kind` (`Technical | Business | Security`), `FileName` (`.md`), `DraftMarkdown`, `PublishedMarkdown`, `Status` (`Draft | PendingApproval | Published`), `ApprovedByAdminId?`, `Version`, `UpdatedUtc`.
2. **Governance Rule (`AI-03`):**
   - Only **Global Organization Administrators** can publish/approve `Global` technical & security Markdown files (`AD-05`).
   - Site owners/authors may submit drafts for site/subsite skills, **never** directly publish them to the live AI context; **admin approval** is mandatory before `PublishedMarkdown` updates.
   - Standard user file uploads/WebDAV cannot directly overwrite governed `SkillDocument` records.

---

## Task 4: Portable Template Packages (`ST-05`, `ST-06`, `ST-08`, `LL-09`)

1. Implement `ITemplateService` producing signed `.zip` archives stored in DB (`Templates` + `FileChunks`) and downloadable on demand:
   - Manifest (`template-manifest.json`): `TemplateId`, `Scope` (`Site | Subsite | List | Library`), `IncludeContent` (`bool`), `IncludeUsersAndPermissions` (`bool`), `IncludeExternalConnectionsMetadata` (`bool`), `SchemaVersion`, `CreatedUtc`, `Sha256Signature`.
   - Archive contents: site/subsite metadata, list definitions (all field schemas, views, validation rules), library metadata, custom apps, skill Markdown drafts, and optional list rows/library `FileChunks` blobs when `IncludeContent = true`.
   - **Mandatory Secrets Exclusion (`ST-08`):** Strip all Vault references, connection strings, PATs, SMTP passwords, webhook secrets, and AI API keys; declare stripped placeholders in `excluded-secrets.json`.
2. Restoring from an approved template (`ST-06`): validate manifest/signature, verify target permissions, apply target site quotas, and create lists/libraries/apps inside a transaction.

---

## Task 5: Quotas, Retention Policies & Backups (`LL-10`, `AD-07`, `SP-04`)

1. **Quota Service (`IQuotaEnforcementService`):**
   - Configure per list/library (`MaxStorageBytes`, `MaxItemCount`, `MaxFileSizeBytes`, `MaxFileCount`, `MaxVersionCount`, `WarningThresholdPercent` e.g. 80%).
   - Enforce synchronously before item creation, upload, or version creation; return `422`/`413` with code `QUOTA_EXCEEDED` and quota status headers/payload when a hard limit would be exceeded.
2. **Retention & Legal Hold (`RetentionPolicy`):**
   - Target by `Site | List | Library | ContentType`; trigger by `AgeDays` (since create or last modified), `Action` (`SoftDelete | PermanentPurge | Archive`), `LegalHold` (`bool`).
   - Objects under active `LegalHold` MUST block both user deletion and retention purge (`409` / skipped with audit log).
3. **Backup & Restore Procedures (`SP-04`):**
   - Implement an admin export/backup orchestrator (`IBackupService`) producing a consistent snapshot manifest across Core DB + Site Content DBs (preserving ACLs, `AuditLogs`, `DataProtectionKeys`, and `FileChunks`) + documented restore validation test.

---

## Verification Gate (Must Pass Before Activity 05)

- [ ] Request with an unconfigured `Host` header is rejected by AAM middleware; non-canonical active host redirects to canonical URL.
- [ ] Template export with-content vs. without-content succeeds, excludes all secrets (`excluded-secrets.json` populated), and restores cleanly into a new subsite.
- [ ] Site skill draft edits are NOT visible in `GetPublishedSkillsAsync` until a Global Admin approves publication.
- [ ] Uploading/inserting beyond `MaxFileSizeBytes` or `MaxItemCount` is blocked with `QUOTA_EXCEEDED`; deleting an item under `LegalHold` is blocked.
