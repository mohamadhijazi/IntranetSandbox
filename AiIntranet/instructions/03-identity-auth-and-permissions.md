# Activity 03: Identity, Authentication, Permissions, Cross-Site Grants & Secrets

**Requirements Covered:** `AA-01`–`AA-07`, `SA-01`–`SA-03`, `XS-01`–`XS-04`, `SP-02`, `SP-03`, `td-7`  
**Prerequisites:** Activity 02 passing.

---

## Goal
Implement authentication (ASP.NET Core Identity + external OIDC/OAuth/SAML/LDAP/AD), user/group administration, hierarchical ACLs with broken inheritance and 4 default site groups, scoped cross-site elevation governance, PATs for desktop/headless clients, Vault/envelope secret management, **database-managed account credential rotation & least-privilege enforcement**, and unified audit logging.

---

## Task 1: Secrets Provider & Redaction (`SA-01`–`SA-03`)

Create `ISecretProvider` in `Intranet.Application` and implementations in `Intranet.Infrastructure`:
1. `HashiCorpVaultSecretProvider` (token/AppRole auth via `HttpClient` against Vault KV v2).
2. `DatabaseEnvelopeSecretProvider` (AES-256-GCM envelope encryption using master key from `SECRETS_MASTER_KEY` environment variable, stored in `VaultFallbackSecrets` table for lightweight self-hosted Docker installs).
3. Rules:
   - Never return plaintext secrets in any REST DTO, log, template export, or AI prompt. Return masked previews (`"sk-...9a2f"` or `"********"`).
   - Every secret read/write/rotation emits an `AuditEvent` (`SecretRead`, `SecretRotated`, etc.).

---

## Task 1B: Database-Managed Account Credential Rotation & Least Privilege (`SA-02`)

Implement `DatabaseManagedAccount`, `ICredentialRotationService`, and provider `IDbCredentialRotator` adapters (`Intranet.Providers` / `Intranet.Security`):

1. **Metadata Entity (`DatabaseManagedAccounts` table — NO plaintext secrets):**
   - `Id`, `AccountName`, `AccountScope` (`CoreDatabase | ContentDatabase | ScopedServiceAccount`), `ContentDatabaseId?`, `LeastPrivilegeRole` (`AppReadWrite | ReadOnlyReporting | RotationAdmin`), `RotationStrategy` (`DualSlot | VaultDynamicLease | EnvelopeKey`), `ActiveSlot` (`SlotA | SlotB`), `SecretRefSlotA`, `SecretRefSlotB`, `RotationIntervalDays`, `GracePeriodMinutes` (default `15`), `LastRotatedUtc`, `NextRotationDueUtc`, `GracePeriodUntilUtc?`, `Status` (`Active | Rotating | GraceCleanupPending | Failed`).
2. **Least-Privilege Separation:**
   - Runtime app & Content DB connections MUST use least-privilege accounts (DML `SELECT/INSERT/UPDATE/DELETE` + list-schema DDL only where explicitly authorized; NEVER `SUPERUSER`/`sysadmin`).
   - Privileged migration/rotation DB credentials are stored separately in Vault (`RotationAdmin`) and accessed ONLY by `IMigrationRunner` or `ICredentialRotationService`.
3. **Zero-Downtime Rotation Workflow (`ICredentialRotationService.RotateAsync(accountId, ct)`):**
   - **If `VaultDynamicLease`:** Request new Vault DB role lease, refresh `IDbConnectionFactory` cache, renew before TTL expiry.
   - **If `DualSlot` (PostgreSQL `ALTER ROLE`, SQL Server `ALTER LOGIN`, MySQL `ALTER USER`):**
     1. Generate cryptographically strong random password (`RandomNumberGenerator`, >= 32 chars).
     2. Update the **inactive** DB login slot (`SlotB` while `SlotA` serves live traffic) via `IDbCredentialRotator`.
     3. Save the new secret into `ISecretProvider` under `SecretRefSlotB`.
     4. Atomically flip `ActiveSlot = SlotB`, set `GracePeriodUntilUtc = UtcNow + GracePeriodMinutes`, update `LastRotatedUtc` and `NextRotationDueUtc`.
     5. Call `IDbConnectionFactory.RefreshCredentialCacheAsync(...)` + `ClearPool` so new connections use `SlotB` immediately while in-flight `SlotA` transactions drain safely.
     6. Once `GracePeriodUntilUtc` expires (`RevokeExpiredGraceCredentialsAsync` via `CredentialRotationJob`), scramble/disable the old slot password and clear grace metadata.
   - **If `EnvelopeKey` (SQLite / service-account secret rotation):** Rotate the DB-stored service-account secret or envelope data-key version in `ISecretProvider` cleanly without assuming multi-user DB engine logins on file-based SQLite.
4. **Access Restriction & Auditing:**
   - Restrict rotation endpoints and `ICredentialRotationService` calls to `GlobalAdmin` or the internal scheduler identity; record `CredentialRotationStarted`, `CredentialRotated`, `CredentialGraceRevoked`, and `CredentialRotationFailed` in `AuditLogs` (never logging passwords).

---

## Task 2: Authentication Pipeline & Providers (`AA-01`–`AA-03`, `SP-02`)

1. Configure ASP.NET Core Identity (`UserEntity`, `RoleEntity`) with password hashing, account `IsActive` enforcement (inactive users immediately fail auth checks even with existing cookies/tokens), and HTTPS-only `HttpOnly`, `SameSite=Lax`, `Secure` cookies.
2. Add pluggable external login handlers configurable without code edits (credentials stored in `ISecretProvider`):
   - **OIDC / OAuth 2.0**: Microsoft Entra ID (Azure AD), Microsoft Account, Google Account, generic SSO. Auto-provision permitted external identities on first sign-in without manual registration (`AA-03`).
   - **SAML 2.0**: Configurable IdP metadata/certificate adapter.
   - **Cross-Platform LDAP / Active Directory**: `Novell.Directory.Ldap.NETStandard` or `System.DirectoryServices.Protocols` supporting LDAPS (`636` / StartTLS) so Linux Docker containers authenticate AD/LDAP cleanly.
3. **Scoped Personal Access Tokens (PATs) & Service Accounts (`API-03`, `LL-07`):**
   - Store SHA-256 hashed tokens (`Prefix`, `TokenHash`, `OwnerUserId` / `ServiceAccountId`, `Scopes`, `SiteId?`, `ExpiresUtc`, `RevokedUtc`).
   - Used by headless API clients and WebDAV/Explorer desktop tools.
4. **Default Closed Gate (`AA-01`):**
   - Register global fallback authorization policy (`RequireAuthenticatedUser()`).
   - Allow anonymous ONLY on: `/about`, `/auth/*`, `/health/live`, and explicitly admin-enabled public headless published routes (checked dynamically per site/list config).

---

## Task 3: Security Groups & Hierarchical ACLs (`AA-04`–`AA-07`)

1. **Group Types (`AA-05`):** Support `OrgUnit`, `NamedRole`, `SubsiteGroup`, `CustomUserGroup`, and `EmailGroup`.
2. **4 Default Site Groups on Every Site Creation (`AA-07`):**
   - `Read` — view `Published` items, files, apps, search hits. **Cannot** view `Draft`/`In Review` versions or edit.
   - `Member` — `Read` + create/edit/delete own/permitted items, upload files, author `Draft` versions, preview own/team drafts, participate in discussions/tasks.
   - `Owner` — `Member` + manage site lists/libraries/views, publish/approve drafts, break inheritance, manage site permissions (Read/Member/Owner), save templates.
   - `Service Super Access` — elevated site automation/connector role with documented profile. **CRITICAL INVARIANT:** `Service Super Access` applies strictly within the granted site, requires admin assignment, is fully audited, and **cannot** bypass `XS-01`–`XS-04` cross-site grants or disable audit logs.
3. **Permission Inheritance Engine (`IPermissionEvaluator`):**
   - Scope chain: `Item/File` -> `List/Library` -> `Subsite` -> `SiteCollection`.
   - Each securable object has `HasUniquePermissions` (`bool`). If `false`, inherit parent ACL; if `true`, evaluate explicit `PermissionEntry` rows (`PrincipalType`, `PrincipalId`, `Mask` flags: `ViewPublished`, `ViewDraftPreview`, `Create`, `Edit`, `Delete`, `ApprovePublish`, `ManageList`, `ManagePermissions`, `ManageSite`).

---

## Task 4: Cross-Site Governance (`XS-01`–`XS-04`)

1. Entity `CrossSiteGrant`:
   - `Id`, `SourceSiteId`, `TargetSiteId`, `TargetResourceType` (`Site | List | Library`), `TargetResourceId`, `AllowedActions` (`Read | Write`), `PrincipalId` (User/Group/ScopedSystemAccount), `RequestedByUserId`, `ApprovedByAdminId`, `BusinessJustification`, `StartsUtc`, `ExpiresUtc`, `RevokedUtc`, `IsActive`.
2. Enforcement:
   - Any cross-site query, lookup hydration, AI tool call, or job referencing another site checks `ICrossSiteGovernanceService.AuthorizeAsync(sourceSiteId, targetSiteId, resourceId, action, principal, ct)`.
   - Must fail (`403 Forbidden`) if no active, unrevoked, non-expired approved grant exists.
   - Admins can immediately set `RevokedUtc = DateTime.UtcNow` to terminate access instantaneously (cache invalidation via `IMemoryCache`/SignalR signal).

---

## Task 5: Unified Audit Logger (`AD-06`, `API-06`)

Implement `IAuditService.RecordAsync(AuditEntry, ct)` writing to `AuditLogs` (`ActorId`, `ActorType`, `Action`, `TargetType`, `TargetId`, `SiteId`, `Scope`, `SourceIp`, `CorrelationId`, `Outcome`, `SanitizedDetailsJson`, `TimestampUtc`).
Capture: login/logout/failed-auth, user/role/group updates, permission breaks, cross-site grant creation/revocation, secret access, list/library/item/draft/publish changes, exports, connector/webhook calls, and AI prompts/generations.

---

## Verification Gate (Must Pass Before Activity 04)

- [ ] Anonymous request to `/api/v1/sites` returns `401 Unauthorized`; request with deactivated user returns `401`/`403`.
- [ ] Broken inheritance test: breaking ACL on a subsite or item removes inherited `Member` access while preserving `Owner` access.
- [ ] Cross-site grant test: access fails before approval, succeeds while active, and immediately returns `403` after expiry or admin revocation.
- [ ] `Service Super Access` test: cannot read another site without an explicit `CrossSiteGrant`, and all its actions produce `AuditLogs`.
- [ ] Secret masking test: storing a key in `ISecretProvider` never appears in logs, API responses, or `AuditLogs.SanitizedDetailsJson`.
- [ ] Credential rotation test (`SA-02`): rotating a dual-slot DB account switches `ActiveSlot` without failing concurrent queries, revokes the previous slot after grace expiry, blocks non-admin rotation triggers (`403`), and records masked `AuditLogs` entries.
