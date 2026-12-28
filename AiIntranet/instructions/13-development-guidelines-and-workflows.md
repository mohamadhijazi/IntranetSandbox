# Development Guidelines & Workflows (Activity 13)

**Purpose:** This document is the operational reference for developers and LLM agents working on the AiIntranet solution. It defines how to add services, domains, endpoints, migrations, and tests so that nothing remains unimplemented, unreferenced, or unverified. Follow these rules exactly for every new feature.

---

## 1. Architecture Layer Responsibilities

| Layer | Project | Responsibility | Depends On |
|-------|---------|----------------|------------|
| **Domain** | `Intranet.Domain` | Entities, value objects, enums, domain events, pure business rules. Zero external packages. | None |
| **Contracts** | `Intranet.Contracts` | Shared DTOs, request/response records, error envelopes, webhook payloads, job message contracts. | Intranet.Domain |
| **Application** | `Intranet.Application` | Use-case interfaces (abstractions), service contracts, validation rules, policy definitions. | Intranet.Domain, Intranet.Contracts |
| **Data** | `Intranet.Data` | Dapper repository implementations, migration SQL runners, database providers (SQLite/Postgres/MySQL/SqlServer), connection factory. | Intranet.Application, Intranet.Providers |
| **Infrastructure** | `Intranet.Infrastructure` | Mail, vault/secrets, backup, malware scanning, libraries/media, file storage adapters. | Intranet.Application, Intranet.Data |
| **Security** | `Intranet.Security` | Authentication handlers (OIDC, LDAP, SAML, Cookies), external login provisioning, password hashing, AAM validation. | Intranet.Application, Intranet.Security |
| **Providers** | `Intranet.Providers` | Database provider packages (Dapper, SqlClient, Sqlite, Npgsql, MySqlConnector), write-gate for SQLite. | Intranet.Application |
| **Web** | `Intranet.Web` | Minimal API endpoints, middleware, MVC controllers, SignalR hubs, WebDAV, health checks, Swagger, DI registration. | All above |
| **Worker** | `Intranet.Worker` | Background job host (in-process by default), scheduled jobs, mail dispatch, retention, indexing. | Intranet.Application, Intranet.Data |
| **Sandbox** | `Intranet.Sandbox` | Isolated execution for user/AI-generated HTML/CSS/JS apps. | Intranet.Application |

**Rule:** No project may reference `Intranet.Web` except test hosts. `Intranet.Domain` has zero package references.

---

## 2. Adding a New Domain Entity

1. Create the record/class in `Intranet.Domain/Entities/`:
   ```csharp
   namespace Intranet.Domain.Entities;

   public sealed class MyEntity
   {
       public required Guid Id { get; init; }
       public required string Name { get; set; }
       public DateTimeOffset CreatedUtc { get; init; }
   }
   ```
2. Add required `using Intranet.Domain.Enums;` if you reference enums.
3. Use `required` init properties for identity fields; mutable setters only for fields that change after creation.
4. Add unit tests in `tests/Intranet.Tests.Unit/` for serialization round-trip and validation.
5. **Never** leave an entity without a corresponding repository interface or usage — an entity with no consumer is dead code.

---

## 3. Adding a New Application Service (Abstraction)

1. Define the interface in `Intranet.Application/Abstractions/`:
   ```csharp
   namespace Intranet.Application.Abstractions;

   public interface IMyFeatureStore
   {
       Task<IReadOnlyList<MyEntity>> GetAllAsync(CancellationToken ct);
       Task<MyEntity?> GetByIdAsync(Guid id, CancellationToken ct);
       Task<Guid> CreateAsync(MyEntity entity, CancellationToken ct);
       Task<bool> UpdateAsync(MyEntity entity, CancellationToken ct);
       Task<bool> DeleteAsync(Guid id, CancellationToken ct);
   }
   ```
2. Always accept `CancellationToken ct` as the last parameter on every async method.
3. Use `Task<T>`, `Task<IReadOnlyList<T>>`, `Task<bool>` — never `Task` void-returning except fire-and-forget jobs.
4. Register the interface + implementation in `Intranet.Web/Program.cs` DI container:
   ```csharp
   builder.Services.AddScoped<IMyFeatureStore, MyFeatureStore>();
   ```
5. **Never** leave an interface without an implementation — that is a broken contract.

---

## 4. Adding a New Data Repository Implementation

1. Implement the interface in `Intranet.Data/`:
   ```csharp
   namespace Intranet.Data;

   public sealed class MyFeatureStore(IDbConnectionFactory connections) : IMyFeatureStore
   {
       public async Task<IReadOnlyList<MyEntity>> GetAllAsync(CancellationToken ct)
       {
           await using var connection = await connections.CreateCoreConnectionAsync(ct);
           var rows = await connection.QueryAsync<MyEntity>(new CommandDefinition(
               "SELECT Id, Name, CreatedUtc FROM MyEntities",
               cancellationToken: ct));
           return rows.ToList().AsReadOnly();
       }
   }
   ```
2. Use Dapper `QueryAsync`/`ExecuteAsync` with `CommandDefinition` and `cancellationToken: ct`.
3. Never concatenate SQL strings. Always use parameterized queries: `new { Id = id }`.
4. Table/column names must come from registered metadata, never from raw user input.
5. Add integration tests in `tests/Intranet.Tests.Integration/` using in-memory SQLite.

---

## 5. Adding a New Minimal API Endpoint

1. Register in `Intranet.Web/Program.cs`:
   ```csharp
   app.MapGet("/api/v1/myfeature", async (IMyFeatureStore store, CancellationToken ct) =>
   {
       var items = await store.GetAllAsync(ct);
       return Results.Ok(items.Select(i => new { i.Id, i.Name, i.CreatedUtc }));
   }).RequireAuthorization(policy => policy.RequireRole("GlobalAdmin"));
   ```
2. Always wrap with `.RequireAuthorization(...)` unless it is explicitly a public health/auth/setup endpoint.
3. Return `Results.Ok(...)`, `Results.Created(...)`, `Results.NoContent()`, `Results.BadRequest(...)`, `Results.NotFound()`, `Results.Unauthorized()`, `Results.Forbid()`.
4. Return `application/problem+json` for errors via `Results.Problem(...)`.
5. Propagate `X-Correlation-Id` from `context.TraceIdentifier` into logs, audit records, and DB error rows.
6. **Never** leave an endpoint that returns `501 NotImplemented` or `throw new NotImplementedException()` — implement it or remove it.

---

## 6. Adding Database Migrations

1. Migration files live in `migrations/{provider}/`:
   - `migrations/sqlite/`
   - `migrations/postgres/`
   - `mysql/` (note: folder name is `mysql`, not `mysql/`)
   - `migrations/sqlserver/`
2. Naming convention: `NNN_description.sql` (e.g., `001_core.sql`, `006_lists_and_versioning.sql`).
3. Migrations run in numeric order. `INSERT` statements must reference tables that already exist in earlier migrations.
4. **Never** put `INSERT` into a table created in a later migration file — this causes runtime `SqliteException`/`SqlException` on startup.
5. Seed data for users/sites/templates goes in `001_core.sql`; list/library/item data goes in `006_*`/`007_*`.
6. Use provider-specific date formats:
   - SQLite/Postgres: `'2026-01-01T00:00:00+00:00'`
   - MySQL: `'2026-01-01 00:00:00.000000'`
   - SqlServer: `'2026-01-01 00:00:00 +00:00'`
7. Use provider-specific binary literals:
   - SQLite/MySql: `X'hex'`
   - Postgres: `decode('hex', 'hex')`
   - SqlServer: `0xhex`
8. Add a unit test that applies migrations in order and verifies no missing-table errors.

---

## 7. Adding a New UI Page / View

1. Vue.js is pure browser-ready (no build step). Files live in `src/Intranet.Web/wwwroot/app/`.
2. View components go in `wwwroot/app/portal-views.js` or `wwwroot/app/components/`.
3. Barrel indexes: create `components/index.js` and `views/index.js` re-exporting modules.
4. Every page that mutates data must call `/api/v1/...` endpoints that require `GlobalAdmin` or appropriate roles.
5. Handle 401/403/409/500 responses with user-friendly messages — never leak stack traces.
6. **Never** leave a UI button that calls a `501` endpoint. If the backend isn't ready, disable the button or hide the section.

---

## 8. Adding Authentication / Auth Providers

1. OIDC/LDAP/SAML handlers live in `Intranet.Security/`.
2. Register providers in `Intranet.Web/Program.cs`:
   ```csharp
   builder.Services.AddScoped<IAuthProviderStore, AuthProviderStore>();
   ```
3. Endpoints: `GET/POST/PUT/DELETE /api/v1/admin/auth/providers`.
4. LDAP config: `Authentication:Ldap:Enabled`, `Host`, `Port` (636 for LDAPS, 389 for StartTLS), `TlsMode`, `UserDnTemplate`, `AutoProvision`.
5. Validate input with SafeLogin regex — reject usernames with `;`, `DROP`, etc.
6. **Never** store plaintext passwords. Use `PasswordHasher<T>` (ASP.NET Core Identity).

---

## 9. Checklist: Before Marking Work Complete

| Check | Requirement |
|-------|-------------|
| Build | `dotnet build Intranet.sln` — 0 warnings, 0 errors |
| Tests | `dotnet test` — all pass (except documented pre-existing failures) |
| Endpoint | No `501 NotImplemented`, no `NotImplementedException`, no `throw new` stubs |
| DI | Every interface has a registered implementation in `Program.cs` |
| Migration | All `INSERT` statements reference tables that exist in earlier migrations |
| Auth | Non-public endpoints have `.RequireAuthorization(...)` |
| Tests | Happy path + permission denial (`401`/`403`) + edge cases covered |
| UI | No button calls an unimplemented endpoint |
| Health | `/health/live` returns 200 even when DB is unconfigured |

---

## 10. Common Pitfalls to Avoid

| Pitfall | Symptom | Fix |
|---------|---------|-----|
| `INSERT` into table created in later migration | `SqliteException: no such table` on startup | Move `INSERT` to migration file after table creation |
| `CancellationToken` as DI service | `InvalidOperationException: Cannot resolve scoped service` | Use `context.RequestAborted` or `IServiceScopeFactory.CreateScope()` |
| Scoped service resolved from singleton | `InvalidOperationException: Cannot resolve scoped service` | Register as Singleton or resolve via `IServiceScopeFactory` |
| Anonymous JSON body binding failure | `Failed to read parameter from request body as JSON` | Read body manually with `StreamReader` + `JsonDocument` |
| Data protection encryption failure | `An error occurred while trying to encrypt the provided data` | Use `AddDataProtection()` without `PersistKeysToDb()` if DB not configured yet |
| Missing `IXmlEncryptor` | `No service for type 'IXmlEncryptor'` | Register `builder.Services.AddSingleton<IXmlEncryptor, XmlEncryptor>()` |
| `context.Request.Body` read twice | `Cannot access a disposed object` | Call `context.Request.EnableBuffering()` before first read |
| SQL string interpolation | SQL injection / syntax error | Always use Dapper parameters: `new { Id = id }` |
| `localStorage` for main platform | Data loss / security violation | Only for exported standalone AI mockup HTML packages |
| `throw new NotImplementedException()` | Runtime 501 on endpoint | Implement the method or remove the endpoint |

---

## 11. Testing Standards

- **Unit tests** (`tests/Intranet.Tests.Unit/`): Mock stores with in-memory fakes. Test happy path, `null` returns, `InvalidOperationException`, inactive users, wrong passwords.
- **Integration tests** (`tests/Intranet.Tests.Integration/`): Use in-memory SQLite with `WebApplicationFactory<Program>`. Test full API flow: configure DB → create admin → login → call endpoint.
- **E2E tests** (`tests/Intranet.Tests.E2E/`): Smoke test health endpoints and setup flow.
- Every feature must include tests for: success, unauthorized (`401`), forbidden (`403`), not found (`404`), conflict (`409`), bad request (`400`).

---

## 12. Definition of Done

A task is complete only when:

- [ ] `dotnet build Intranet.sln` → 0 warnings, 0 errors
- [ ] `dotnet test` → all tests pass (except pre-existing documented failures)
- [ ] No `501 NotImplemented` endpoints remain
- [ ] No `throw new NotImplementedException()` remains
- [ ] Every new interface has a registered implementation
- [ ] Every new endpoint has auth (unless explicitly public)
- [ ] Every migration `INSERT` targets an existing table
- [ ] Unit + integration tests cover happy path + denial + edge cases
- [ ] UI has no buttons calling unimplemented endpoints
- [ ] `/health/live` returns 200 even with no DB configured

---

## 13. Migration Order Reference

| File | Creates | Seeds |
|------|---------|-------|
| `001_core.sql` | Users, Sites, Templates, ContentDatabases, AuthProviders, VaultFallbackSecrets | Admin/user1 users, Home site, Wiki template, Core database |
| `002_content_storage.sql` | FileChunks | — |
| `003_identity_security.sql` | UserGroups, Groups, SecurableObjects, PermissionEntries | — |
| `004_acl_objects.sql` | ACL entries | — |
| `005_subsites.sql` | Subsites | — |
| `006_lists_and_versioning.sql` | Lists, ListItems, ListItemVersions, ListViews | Announcements, Tasks lists + 4 items + 4 versions |
| `007_libraries_media.sql` | Libraries, LibraryItems, LibraryFileVersions, LibraryLocks | Documents library + 1 item + 1 file version + readme.txt chunk |

**Rule:** New migration files must be numbered sequentially after the highest existing number. Do not skip numbers.

---

## 14. Reporting Status

When work is complete, provide:

1. **Build status:** `dotnet build` — passed/failed with warning count
2. **Test status:** `dotnet test` — passed/failed count
3. **Endpoints added:** List of `METHOD /api/v1/...` routes
4. **Domain entities added:** List of classes in `Intranet.Domain/Entities/`
5. **Migrations added:** List of SQL files and what they create/seed
6. **Tests added:** List of test classes and what they cover
7. **Known issues:** Any pre-existing failures or deliberate limitations
