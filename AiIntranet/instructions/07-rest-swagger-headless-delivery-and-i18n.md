# Activity 07: REST API, Swagger Governance, Headless Delivery & i18n

**Requirements Covered:** `PF-06`–`PF-08`, `API-01`–`API-06`, `TC-03`, `TR-03`, `TR-10`, `td-8`, `td-14`  
**Prerequisites:** Activity 06 passing.

---

## Goal
Expose the complete versioned REST API (`/api/v1/...`) serving **both the headed Vue UI and external headless consumers**, generate environment-scoped Swagger/OpenAPI docs, implement headless delivery semantics (locale fallback, `?preview=true`, `ETag`, per-site CORS), rate limiting, and API audit logging.

---

## Task 1: Complete Versioned REST Resource Surface (`Intranet.Api`)

Implement controllers / minimal API endpoints under `/api/v1/...` (all calling `Intranet.Application` commands/queries):

1. **Auth & Navigation Discovery:**
   - `/api/v1/auth/{login,logout,external,pats,me}`
   - `/api/v1/me/navigation` (returns caller-authorized site collections, recent/pinned sites, subsites, lists, libraries, and custom apps for instant sidebar/menu rendering)
2. **Sites, Subsites & Templates:** `/api/v1/sites`, `/api/v1/sites/{siteId}/tree` (full permission-trimmed subsite/list/library/page/app hierarchy), `/api/v1/sites/{siteId}/subsites`, `/api/v1/templates/{export,import}`
3. **Lists & Headless Content Delivery:**
   - Management: `/api/v1/sites/{siteId}/lists`, `.../columns`, `.../views`, `.../validation-rules`, `.../permissions`
   - Items & Versioning: `/api/v1/sites/{siteId}/lists/{listId}/items` (`GET`, `POST`, `PUT`, `PATCH`, `DELETE`), `.../bulk`, `.../export?format=csv|json`, `.../versions`, `.../versions/{vId}/compare/{otherId}`, `.../versions/{vId}/restore`, `.../publish`, `.../unpublish`, `.../archive`
   - **Bulk contract:** `POST .../items/bulk` accepts `{"operation":"publish|unpublish|archive|delete","ids":[],"idempotencyKey":null}` or a typed per-item operation DTO. It returns `{"total":N,"succeeded":N,"failed":N,"results":[{"resourceId":"...","success":true,"status":200,"error":null}]}`. Each result uses the same stable error codes and never exposes protected resources. The overall HTTP status is `200` for a completed partial batch, `400` for an invalid batch request, `401`/`403` when the caller is not authorized for the batch, and `409` when any successful result depends on a stale `If-Match`/ETag; process all independent items even when others fail.
   - **Query, Filter, Sort, Group & Headless Delivery on `GET .../items` and `GET .../items/{idOrSlug}`:**
     * `?status=published|draft|inReview|scheduled|archived` (default: `published`; non-published requires `ViewDraftPreview`)
     * `?preview=true` (or `X-Preview-Token` header) returns latest draft if authorized, `403` otherwise
     * `?locale=ar&fallbackLocale=en` resolves localized labels and localized content fields with fallback
     * `?fields=id,title,slug,author` projects only requested fields
     * `?viewId={guid}` applies saved `ListView` filters, columns, and default sort
     * `?q=...` keyword filter + structured `?filter=field:op:value` supporting `eq`, `ne`, `contains`, `startsWith`, `gt`, `gte`, `lt`, `lte`, `in`, `between`, `isEmpty` across all 15+ field types (including server-side `.NET` lookup/people pre-filtering)
     * `?sort=-updatedUtc,title` multi-column sort, `?groupBy=status` grouped facet counts, `&page=1&pageSize=25`
     * `ETag` + `If-None-Match` (`304 Not Modified`) and `If-Match` (`409 Conflict` on stale write)
4. **Libraries & Media:** `/api/v1/sites/{siteId}/libraries/.../items` (`GET` supporting folder `?path=`, `?q=`, `?ext=`, `?filter=`, `?sort=`, plus `upload`, `download`, `stream`, `move`, `copy`, `rename`, `captions`, `thumbnails`, `versions`, `publish`, `preview`, `permissions`)
5. **Search, Jobs, Mail, Connectors, Content Webhooks, AI, Governance:**
   - `/api/v1/search`
   - `/api/v1/sites/{siteId}/jobs`
   - `/api/v1/sites/{siteId}/webhooks` (content webhook subscriptions & delivery history)
   - `/api/v1/sites/{siteId}/connectors`
   - `/api/v1/sites/{siteId}/ai/{chat,apps,skills,usage}`
   - `/api/v1/admin/{users,groups,roles,content-databases,aam,cross-site-grants,retention,quotas,backups,errors,audits,translations,ai-providers,smtp,vault}`
   - `/api/v1/admin/vault/accounts` and `/api/v1/admin/vault/accounts/{id}/rotate` (database-managed account inventory & on-demand credential rotation, strictly `GlobalAdmin`)

* **Reminder:** NO inbound GraphQL or OData server endpoints. Only REST + Swagger, SignalR, WebDAV/Explorer, and webhooks.

---

## Task 2: Environment-Scoped Swagger/OpenAPI (`PF-08`, `API-02`, `TC-03`)

1. Configure Swashbuckle / Microsoft.AspNetCore.OpenApi with **per-environment documents** (`development`, `test`, `production`):
   - In `production`, disable/hide dev-only diagnostic endpoints and require authenticated admin/developer role (or config toggle) to view `/swagger`; apply a custom `IDocumentFilter` that removes endpoints/operations the caller is not authorized to invoke (`API-02`) and strips default/example secret values.
2. Document every endpoint with: Bearer/Cookie/PAT security schemes, request/response DTO schemas, `ApiProblemDetails` (`400`, `401`, `403`, `404`, `409`, `413`, `422`, `429`), pagination headers, and idempotency header.
3. Add a build/CI integration test verifying `/swagger/{environment}/swagger.json` generates cleanly with zero Swashbuckle schema collisions. Keep `environment` as `development`, `test`, or `production`; do not publish a separate `/swagger/v1/swagger.json` route unless a compatibility alias is explicitly approved.

---

## Task 3: Centralized Translation & Localization Service (`PF-06`)

1. Create `TranslationEntry` table (`Key`, `Locale`, `Value`, `SiteId?` for site overrides, `UpdatedUtc`).
2. `ILocalizationService`:
   - Resolves UI label dictionary (`GET /api/v1/i18n/{locale}.json` cached with ETag) for the headed Vue UI.
   - Resolves localized list/field labels and content field values for headless REST queries (`?locale=xx` -> site `DefaultLocale` -> `"en"` fallback).

---

## Task 4: Configurable Per-Site CORS, Rate Limiting & API Auditing (`API-05`, `API-06`)

1. **Dynamic Per-Site CORS (`ICorsPolicyProvider`):**
   - Evaluate `SiteCollection.CorsAllowedOriginsJson` so external headless apps on approved domains can fetch published/authorized REST data securely without opening wildcard `*` CORS with credentials.
2. **Rate Limiting (`API-05`):**
   - Configure ASP.NET Core `RateLimiter` partitioned by: `UserId`, `GroupId`, `ServiceAccountId`, `SiteId`, or client `IP`.
   - Return `429 Too Many Requests` with `Retry-After` header and safe `ApiProblemDetails` envelope (never disclose internal limit algorithms/thresholds beyond retry timing).
3. **API Audit Middleware (`API-06`):**
   - Log every API request (`GET`, `HEAD`, `POST`, `PUT`, `PATCH`, `DELETE`, and `OPTIONS`) to `AuditLogs` with actor, route/template, target resource, status code, source IP, `X-Correlation-Id`, result, and sanitized request metadata. Exclude only public infrastructure probes (`/health/*`) and explicitly unauthenticated static assets; never log bodies that may contain passwords, tokens, prompt content, connection strings, or AI/provider secrets.
   - Keep one audit record per attempted operation, including denied (`401`/`403`) and failed (`4xx`/`5xx`) requests. Bulk responses must create an aggregate audit entry plus per-resource outcomes when authorized to inspect those resources.

---

## Verification Gate (Must Pass Before Activity 08)

- [ ] Integration test validates `/swagger/{environment}/swagger.json` builds with zero errors, and unauthenticated production Swagger request is denied or omits restricted operations per policy.
- [ ] Headless query `?locale=fr` falls back cleanly to site default locale for missing keys and returns `304 Not Modified` when `If-None-Match` matches current `ETag`.
- [ ] Stale `If-Match` header on `PUT` returns `409 Conflict`; duplicate `POST` with identical `Idempotency-Key` returns cached original response without duplicating rows.
- [ ] Dynamic CORS rejects unapproved origins and allows configured site origins; rate-limit test returns `429` with `Retry-After` and `ApiProblemDetails`.
- [ ] Bulk `POST` operations report per-resource success/failure, process independent resources, and return no protected-resource details for unauthorized or failed resources.
- [ ] API audit integration verifies successful, denied, and failed requests create sanitized `AuditLogs` entries with actor, route, status, source IP, and correlation ID.
