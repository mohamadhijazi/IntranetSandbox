# Activity 02: Database Abstraction, 4 Providers, Chunked BLOBs & Portability

**Requirements Covered:** `PF-03`, `PF-04`, `ST-03`, `ST-04`, `TR-02`, `TR-05`, `td-6`  
**Prerequisites:** Activity 01 passing.

---

## Goal
Implement provider-neutral database access supporting **PostgreSQL, Microsoft SQL Server, MySQL, and SQLite**, store **DataProtection keys** and **chunked file BLOBs** inside database-managed storage, build the **Content Database Registry**, and enforce SQLite lock safety + dynamic SQL identifier allowlisting.

---

## Task 1: Core vs. Content Database Architecture

Design `IDbConnectionFactory` and `DatabaseProviderOptions` (`Database:Provider` = `Postgres | SqlServer | MySql | Sqlite`):

1. **Core Database (`CoreDbContext` + Dapper):**
   - Stores stable system tables: `Users`, `Roles`, `Groups`, `UserGroups`, `ContentDatabases`, `DatabaseManagedAccounts`, `Sites`, `AlternateAccessMappings`, `PermissionEntries`, `CrossSiteGrants`, `Templates`, `SkillFiles`, `CustomApps`, `Translations`, `Connectors`, `ContentWebhookSubscriptions`, `ContentWebhookDeliveries`, `WebhookOutbox`, `MailQueue`, `InboundMailItems`, `ScheduledJobs`, `JobLocks`, `AuditLogs`, `ErrorRecords`, `DataProtectionKeys`, `Quotas`, `RetentionPolicies`, `VaultFallbackSecrets`.
2. **Content Database Registry (`ContentDatabase` entity):**
   - Columns: `Id`, `Name`, `Provider`, `EncryptedConnectionStringRef` (Vault key or encrypted secret ref — never plaintext), `MaxCapacityBytes`, `CurrentUsedBytes`, `IsDefault`, `IsActive`, `CreatedUtc`.
   - Every `SiteCollection` references `ContentDatabaseId`. A site collection's dynamic list tables and `FileChunks` live in its assigned Content Database (which defaults to the Core DB for single-DB/SQLite installs, or separate DBs on Postgres/SQL Server/MySQL per `ST-03`–`ST-04`).

---

## Task 2: Provider Adapters (`Intranet.Providers`)

Implement `IDbDialectAdapter` per provider (`PostgresDialect`, `SqlServerDialect`, `MySqlDialect`, `SqliteDialect`):

| Responsibility | Postgres | SQL Server | MySQL | SQLite |
| :--- | :--- | :--- | :--- | :--- |
| Identifier quoting | `"col"` | `[col]` | `` `col` `` | `"col"` |
| Binary BLOB column | `BYTEA` | `VARBINARY(MAX)` | `LONGBLOB` | `BLOB` |
| JSON column | `JSONB` | `NVARCHAR(MAX)` | `JSON` | `TEXT` |
| Pagination SQL | `LIMIT @Take OFFSET @Skip` | `OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY` | `LIMIT @Take OFFSET @Skip` | `LIMIT @Take OFFSET @Skip` |
| Parameter types | Native (`Npgsql`) | Native (`Microsoft.Data.SqlClient`) | Native (`MySqlConnector`) | Native (`Microsoft.Data.Sqlite`) |

### Mandatory SQLite Concurrency Rules
* On SQLite connection open, execute:
  ```sql
  PRAGMA journal_mode = WAL;
  PRAGMA synchronous = NORMAL;
  PRAGMA busy_timeout = 5000;
  PRAGMA foreign_keys = ON;
  ```
* Wrap all SQLite write transactions through an `ISqliteWriteGate` (`SemaphoreSlim(1, 1)` singleton) when running `InProcess` to prevent `SQLITE_BUSY` errors.

---

## Task 3: Strict Dynamic SQL Identifier Allowlist & Dapper Helpers

Create `SqlIdentifierValidator` in `Intranet.Data`:

1. Regex rule: `^[a-zA-Z_][a-zA-Z0-9_]{0,62}$` AND must NOT match SQL reserved keywords (`SELECT`, `DROP`, `UNION`, `WHERE`, `--`, `;`, etc.).
2. **Double verification:** Any table or column identifier used in dynamic list queries MUST exist in the cached `ListSchemaMetadata` loaded from the DB AND pass `SqlIdentifierValidator.ValidateAndQuote(dialect, identifier)`.
3. **Rule:** Never interpolate user values into SQL strings. All values go through Dapper `DynamicParameters` with explicit `DbType` and `CommandTimeout` + `CancellationToken` (`new CommandDefinition(sql, param, transaction, commandTimeout, cancellationToken: ct)`).

---

## Task 4: Database-Backed `DataProtection` Keys (`PF-04`)

1. Implement `DatabaseXmlRepository : IXmlRepository` using `DataProtectionKeys` table (`Id`, `FriendlyName`, `XmlPayload`, `CreatedUtc`).
2. Configure ASP.NET Core `builder.Services.AddDataProtection().PersistKeysToDb()` and protect keys at rest using Vault/Master Key (`IXmlEncryptor` envelope encryption).
3. **Why:** Mounting the database on a fresh Docker container restores auth cookies, anti-forgery tokens, and encrypted tokens without server-file dependencies.

---

## Task 5: Chunked BLOB Storage (`FileChunks`) & Transactional Outbox

1. Define `IBlobChunkStore` backed by table `FileChunks` (`FileVersionId`, `ChunkIndex`, `ByteOffset`, `Length`, `Sha256`, `Data`):
   - Default chunk size: `2 MB` (`2,097,152` bytes) — configurable (`Storage:ChunkSizeBytes`).
   - Implement `WriteStreamAsync(fileVersionId, Stream, ct)` (streams chunk-by-chunk without loading entire file in RAM).
   - Implement `ReadRangeAsync(fileVersionId, long offset, long length, Stream destination, ct)` (fetches only overlapping `ChunkIndex` rows for `HTTP 206` video/file streaming).
2. Also define `IStorageProvider` abstraction so DB-chunked storage is default and S3/MinIO-compatible DB-indexed storage can be plugged in via configuration if needed.
3. Define `OutboxMessages` table (`Id`, `EventType`, `AggregateId`, `SiteId`, `PayloadJson`, `CorrelationId`, `Status`, `RetryCount`, `NextAttemptUtc`, `CreatedUtc`) for atomic commits of content changes + search indexing / content webhooks.

---

## Task 6: Migrations & Portability Tests

1. Define `IDbConnectionFactory.RefreshCredentialCacheAsync(contentDatabaseId, ct)` so credential rotations atomically swap cached connection strings and invoke provider pool clearing (`ClearPool`) without dropping active requests.
2. Organize provider migrations in `migrations/{sqlite,postgres,sqlserver,mysql}/` (or EF Core + fluent SQL migration runner `IMigrationRunner`).
3. Run startup migration check on `Intranet.Web` boot (with idempotent version table `__SchemaMigrations`).

---

## Verification Gate (Must Pass Before Activity 03)

- [ ] SQLite integration test runs 20 concurrent read/write tasks via `ISqliteWriteGate` with zero `SQLITE_BUSY` failures.
- [ ] `SqlIdentifierValidator` unit tests reject SQL injection attempts (`"Users; DROP TABLE--"`, `"1bad"`, empty strings, overlong strings).
- [ ] `IBlobChunkStore` test streams a 7 MB synthetic file into chunks and accurately reads an arbitrary middle byte range `[2_500_000 .. 4_300_000]` without buffering the full file.
- [ ] Mounting an already-migrated DB onto a second `WebApplicationFactory` instance preserves `DataProtection` decryption of cookies/tokens.
