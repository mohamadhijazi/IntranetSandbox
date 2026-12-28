# Global Guardrails & Contracts (Always Load With Every Activity)

**Every LLM implementing any part of this system MUST obey every rule on this page without exception.**

---

## 1. Forbidden Shortcuts & Anti-Patterns (NEVER DO THESE)

1. **NO Node.js / npm / Frontend Build Tools:** Never create `package.json`, `node_modules`, `vite.config.*`, `webpack.*`, `.vue` SFC compilers, TypeScript transpile steps, or Next/Nuxt SSR. Use **pure Vue.js 3** via downloaded browser-ready JS/CSS files under `src/Intranet.Web/wwwroot/vendor/` and native `<script type="importmap">`.
2. **NO Inbound GraphQL or OData Servers:** Never install `HotChocolate` or `Microsoft.AspNetCore.OData` server packages. Public programmatic APIs are **strictly versioned REST + Swagger/OpenAPI**. GraphQL, OData, and REST in `ConnectorService` are **outbound client adapters only**.
3. **NO Mutable Server-Directory User Storage:** Never save user uploads, videos, custom apps, templates, Markdown skills, or ASP.NET `DataProtection` keys to local server paths (`C:\...`, `/app/uploads`, `/var/data`). Everything user- or config-managed must live in the configured **database** (or DB-managed storage provider).
4. **NO SQL Value String Interpolation:** Never build SQL like `$"WHERE Title = '{val}'"`. Always pass values via Dapper parameters. Table/column names must be resolved from registered list metadata and validated against a strict `^[a-zA-Z_][a-zA-Z0-9_]{0,62}$` identifier allowlist before SQL construction.
5. **NO Same-Origin Custom App JS Execution:** User- or AI-generated HTML/CSS/JS apps stored in libraries MUST execute inside `<iframe sandbox="allow-scripts">` (without `allow-same-origin` or on an isolated origin) and talk to the host solely through a typed `postMessage` bridge. Never share main session cookies or `localStorage`.
6. **NO Offline `localStorage` for Main Platform:** `localStorage` offline persistence is **only** for exported standalone AI custom mockup HTML packages (`AI-09`), never for the main intranet.
7. **NO Legacy .NET Framework Auth:** Never reference `System.Web.Security`, `MembershipProvider`, or `DotNetOpenAuth`. Use **ASP.NET Core Identity**, `OpenIdConnect`, `OAuth 2.0`, `SAML 2.0`, and cross-platform `LDAP`/`LDAPS`.
8. **NO Unauthenticated Endpoints or Raw Exceptions:** Every endpoint requires auth except `/about`, `/auth/*`, `/health/live`, and explicitly admin-enabled public headless published read routes. Browser errors must never leak stack traces, SQL, paths, or secrets.
9. **NO Separate Worker Process Required by Default:** Cron jobs, mail queues, indexing, retention, and webhook dispatch run **in-process inside `Intranet.Web`** (`Worker:Mode=InProcess`) by default so SQLite never hits cross-process file locks.

---

## 2. Project Dependency Direction (Clean Architecture)

```text
  Intranet.Web  ──┐
  Intranet.Api  ──┼──▶ Intranet.Application ──▶ Intranet.Domain ◀── Intranet.Data / Intranet.Providers
  Intranet.Worker─┘           │                       ▲           ◀── Intranet.Infrastructure
  Intranet.Sandbox────────────┘                       │           ◀── Intranet.Security
                     (All reference Intranet.Contracts)
```

* **`Intranet.Domain` MUST have ZERO package references** to ASP.NET Core, EF Core, Dapper, MailKit, Vault, Vue.js, or database drivers.
* **No project may reference `Intranet.Web`** except test hosts (`WebApplicationFactory`).
* **`Intranet.Contracts`** holds shared DTOs, enums, REST envelopes, webhook payloads, and job message contracts.

---

## 3. Shared REST API & Error Contracts

### URL & Versioning Convention
* Versioned base route: `/api/v1/...`
* Sites route: `/sites/{siteSlug}/...` (headed & scoped API routes)
* Swagger endpoints: `/swagger/{env}/swagger.json` (only enabled/filtered per environment & caller permissions)

### Standard Pagination & List Envelope
```json
{
  "items": [],
  "page": 1,
  "pageSize": 25,
  "totalCount": 0,
  "hasMore": false,
  "locale": "en",
  "correlationId": "0HN..."
}
```

### Standard Error Envelope (`application/problem+json`)
```json
{
  "type": "https://intranet.local/errors/validation",
  "title": "Validation failed",
  "status": 400,
  "code": "VALIDATION_ERROR",
  "detail": "One or more fields are invalid.",
  "correlationId": "0HN...",
  "errors": { "slug": ["Slug must be unique within the list."] },
  "retryAfterSeconds": null
}
```
* **External responses (`4xx`/`5xx`)** must never contain stack traces, connection strings, SQL text, or external AI/SMTP raw responses.
* Every unhandled exception logs a `ClassifiedErrorRecord` to the core DB (viewable only by authenticated Global Admins) tagged with `correlationId`.

### Required HTTP Headers & Concurrency Rules
* Propagate `X-Correlation-Id` across HTTP responses, `ILogger` scopes, DB error rows, jobs, webhooks, and outbound HTTP calls.
* Mutations on items/files require optimistic concurrency via `If-Match` / `ETag` or `RowVersion`; mismatch MUST return **`409 Conflict`**.
* Mutating POST endpoints (payments/bulk/webhooks/item create) support `Idempotency-Key`.

---

## 4. Authorization & Visibility Invariants

1. **Same rules everywhere:** Headed UI, Headless REST API, SignalR hubs, WebDAV/Explorer endpoints, scheduled jobs, and search results MUST call the same `IAuthorizationService` / `IPermissionEvaluator` in `Intranet.Application` / `Intranet.Security`.
2. **Draft vs. Published isolation:** Standard `Read` users MUST NEVER see `Draft`, `In Review`, or `Scheduled` (future) items, versions, search hits, or files — even if they pass `?preview=true` or guess a version ID.
3. **`Service Super Access` containment:** Site-level `Service Super Access` never overrides `CrossSiteGrant` (`XS-01`–`XS-04`) or disables audit recording.
4. **Secret masking:** Redact keys matching `*secret*`, `*password*`, `*token*`, `*apikey*`, `*connectionstring*`, `Authorization` in logs, audit metadata, templates, and AI transcripts.

---

## 5. Mandatory Coding Standards for Small LLMs

* Use **file-scoped namespaces** (`namespace Intranet.Domain.Entities;`), nullable reference types enabled (`<Nullable>enable</Nullable>`), and `CancellationToken ct` on all async methods.
* Keep each class focused and under ~250 lines; put interfaces in `Intranet.Application.Abstractions` and implementations in `Intranet.Data` / `Intranet.Infrastructure` / `Intranet.Security`.
* Never ignore compiler warnings on nullable/async (`CS86xx`, `CS4014`).
* Every activity must include unit or integration tests in `tests/Intranet.Tests.*` proving the happy path, permission denial (`403`/`401`), and edge cases.
