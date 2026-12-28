# AI Intranet & Hybrid CMS — Master Implementation Orchestrator Plan

This document is the **orchestrator control plane** for building the platform specified in [requirements.html](requirements.html) and [technical-design.html](technical-design.html) using the small-LLM activity playbooks in [instructions/00-README.md](instructions/00-README.md).

---

## 1. Orchestrator Operating Protocol

### Context & Dispatch Rules for Small-LLM Workers
Small LLMs perform best on tightly bounded vertical slices and drift when overloaded. For **every** worker assignment, the orchestrator MUST:
1. **Limit context strictly** to:
   - [instructions/00-guardrails-and-contracts.md](instructions/00-guardrails-and-contracts.md) (always mandatory)
   - The single active playbook (`instructions/NN-*.md`)
   - Only the files relevant to the current task block
2. **Assign one task block at a time** inside an activity (e.g., `Activity 02 / Task 3` — never "implement all of Activity 02 through 05 in one prompt").
3. **Require concrete evidence before marking any step `DONE`:**
   - Exact files created/modified
   - `dotnet build Intranet.sln` output (`0 warnings`, `0 errors`)
   - `dotnet test` pass summary for that activity's **Verification Gate**
   - `docker compose` build/config/up verification whenever container files, dependencies, or infrastructure services change (Docker must evolve continuously with every wave, never deferred to the end)
   - No skipped release-gate test may remain without an explicit approved blocker and owner
4. **Enforce Hard Reject Triggers immediately** — reject and revert any worker output that introduces:
   - `package.json`, `node_modules`, Vite/Webpack/Rollup, `.vue` SFC compilers, or Node.js in Dockerfiles
   - Inbound GraphQL (`HotChocolate`) or inbound OData server endpoints
   - Any non-pure dependency inside `Intranet.Domain` (EF Core, Dapper, ASP.NET Core, MailKit, Vault, Vue)
   - String-interpolated SQL values or unvalidated dynamic SQL identifiers
   - Mutable local server-disk storage for user files, apps, templates, or `DataProtection` keys
   - Same-origin `<script>` execution for user/AI HTML+JS apps (must use `<iframe sandbox="allow-scripts">` without `allow-same-origin` + `postMessage`)
   - Plaintext secrets in appsettings, logs, template exports, error payloads, or `AuditLogs`

### Worker Handoff Report Template
Every worker/subagent must return this exact summary at the end of a task:

```markdown
- Activity & Task: <e.g., Activity 03 / Task 1B>
- Files Changed: <paths>
- Build Output: <exact dotnet build result>
- Test Output: <exact dotnet test filter + pass/fail counts>
- Docker Check: <e.g., docker compose build/config result or N/A>
- Gate Items Satisfied: <checklist items verified>
- Open Risks / Blockers: <none or specific gap>
```

---

## 2. Execution Waves & Dependency Graph

```text
Wave 1 (Strictly Sequential Core Backbone)
  [01 Foundation & Docker] ─▶ [02 DB & 4 Providers] ─▶ [03 Auth, ACLs, Vault & DB Rotation] ─▶ [04 Sites, AAM, Templates & Skills]
                                                                                                            │
Wave 2 (Sequential Hybrid CMS & API Contract)                                                               ▼
  [05 Lists, 15+ Fields, Batched Lookups, Draft/Publish/Preview] ─▶ [06 Libraries, Chunked Video & Explorer] ─▶ [07 REST, Swagger, Headless & i18n]
                                                                                                                        │
Wave 3 (Parallelizable Once Wave 2 API Contracts Freeze)                                                                ▼
  ├──▶ [08 Pure Vue.js Headed UI & 10 Templates] ───────────────────────────┐
  └──▶ [09 Search, SignalR, InProcess Cron Jobs & Optional Sandbox] ────────┴──▶ Wave 4 (Parallelizable Over Wave 3 Services)
                                                                                   ├──▶ [10 SMTP, Inbound Email, Content Webhooks & Outbound Connectors]
                                                                                   └──▶ [11 8 AI Providers, Quotas, Chatbot & Sandboxed App Builder]
                                                                                                │
                                                                                                ▼
                                                                                 Wave 5 [12 Full Multi-DB, Security, E2E & Acceptance Gate]
```

---

## 3. Master Execution Tracker

| Wave | Step | Activity Playbook | Primary Deliverables | Exit Gate (Must Pass Before Next) | Status |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **1** | **1.1** | [01-solution-foundation-and-docker.md](instructions/01-solution-foundation-and-docker.md) | `Intranet.sln` (14 projects), `ArchitectureTests`, `X-Correlation-Id`, `ErrorRecords`, `/health/{live,ready}`, `Worker:Mode=InProcess`, `docker/` (`Dockerfile.web`, `Dockerfile.worker`, `Dockerfile.sandbox`, `proxy/`, `docker-compose.{yml,dev.yml,prod.yml}`, `.env.example`) | `ArchitectureTests` green; generic `ProblemDetails`; `docker compose config` & `docker compose build web` pass (non-root UID `10001`, zero Node.js, `/health/live` `200`) | `[ ]` |
| **1** | **1.2** | [02-database-abstraction-and-providers.md](instructions/02-database-abstraction-and-providers.md) | Postgres/SQL Server/MySQL/SQLite adapters, `WAL` + `ISqliteWriteGate`, `SqlIdentifierValidator`, DB `DataProtection`, `FileChunks`, `ContentDatabases`, `DatabaseManagedAccounts`, `OutboxMessages` | 20 concurrent SQLite ops lock-free; SQL identifier injection rejected; 7 MB chunked range read; DB mount restores `DataProtection` | `[ ]` |
| **1** | **1.3** | [03-identity-auth-and-permissions.md](instructions/03-identity-auth-and-permissions.md) | Identity + OIDC/OAuth/SAML/LDAP/AD, PATs, 4 default site groups + bounded `Service Super Access`, broken ACLs, `CrossSiteGrant`, `ISecretProvider` (Vault + envelope), **DB credential rotation (`SA-02`)**, `AuditLogs` | Unauth `401`; deactivated user rejected; broken ACL + `CrossSiteGrant` revocation `403`; dual-slot DB rotation zero-downtime + grace expiry + audit | `[ ]` |
| **1** | **1.4** | [04-sites-templates-and-governance.md](instructions/04-sites-templates-and-governance.md) | `/sites/` routing, subsites, AAM host/TLS middleware, signed template export/import (secrets stripped), Markdown skill approval flow, quotas, retention/legal hold, backup/restore | Bad `Host` rejected; template export excludes secrets & restores; unapproved skill draft hidden; quota & `LegalHold` enforced | `[ ]` |
| **2** | **2.1** | [05-hybrid-cms-lists-fields-and-versioning.md](instructions/05-hybrid-cms-lists-fields-and-versioning.md) | Dynamic DDL lists, **all 15+ CMS/headless field types**, **batched `.NET` lookup resolution**, **major/minor `Draft`/`In Review`/`Published`/`Scheduled`/`Archived`**, `?preview=true`, diff & restore | All 15+ field validators pass; cross-DB `.NET` lookup batch test passes; `Read` user isolated from `Draft` & `?preview=true`; publish queues outbox | `[ ]` |
| **2** | **2.2** | [06-libraries-media-streaming-and-explorer.md](instructions/06-libraries-media-streaming-and-explorer.md) | Chunked BLOB libraries, blacklist + magic-bytes + ClamAV (`av` Compose profile), draft/publish file versions, **`HTTP 206` video streaming + lazy-download fallback**, WebDAV/Explorer + PAT auth | `.exe`/EICAR blocked via ClamAV container/mock pre-storage; `206` byte-range streaming verified; oversized/unsupported video returns `LazyDownloadFallback`; WebDAV `PROPFIND`/`PUT`/`GET` works via PAT | `[ ]` |
| **2** | **2.3** | [07-rest-swagger-headless-delivery-and-i18n.md](instructions/07-rest-swagger-headless-delivery-and-i18n.md) | Versioned `/api/v1/...` headed+headless REST endpoints, `/me/navigation`, `/sites/{id}/tree`, rich structured `?filter=`/`?sort=`/`?groupBy=`/`?viewId=`/`?q=`, env-filtered Swagger, `?preview=true`, `?locale=` fallback, `ETag`/CORS, rate limits, `/api/v1/admin/vault/accounts/{id}/rotate` | Swagger JSON builds clean; navigation tree + multi-operator filtering + locale fallback + `304` `ETag` + `409` `If-Match` + `Idempotency-Key` verified; CORS & `429` pass | `[ ]` |
| **3** | **3.1** | [08-pure-vuejs-headed-ui-and-templates.md](instructions/08-pure-vuejs-headed-ui-and-templates.md) | Zero-Node Vue 3 (`wwwroot/vendor/` + `importmap`), Intranet Hub + sidebar/breadcrumb navigation + URL-synced deep links, easy list/library filtering/sorting/grouping/saved views/bulk actions, dynamic 15+ field forms, video player + fallback UI, share/admin consoles (incl. DB rotation), **all 10 templates + SignalR whiteboard** | Zero `package.json`/Node; SHA-256 manifest matches; zero CSP/console errors; usable at `375px` & `200%` zoom; full user navigation, multi-column filtering, draft/preview/publish & restore verified | `[ ]` |
| **3** | **3.2** | [09-search-realtime-jobs-and-sandbox.md](instructions/09-search-realtime-jobs-and-sandbox.md) | Permission/draft-trimmed search + text extraction, authorized SignalR hubs, `InProcess` cron scheduler (`ScheduledPublishJob`, `CredentialRotationJob`, `RetentionSweepJob`, business jobs) + DB leases, `Intranet.Sandbox` + `Dockerfile.worker`/`Dockerfile.sandbox`/`search` Compose profiles | Search trims unauthorized & `Draft` items; SignalR rejects unauthorized joins; `ScheduledPublishJob` & `CredentialRotationJob` run lock-safe; `docker compose --profile scaleout --profile sandbox --profile search build` & start healthy | `[ ]` |
| **4** | **4.1** | [10-smtp-inbound-email-and-connectors.md](instructions/10-smtp-inbound-email-and-connectors.md) | Outbound MailKit queue + rate limits, inbound IMAP/gateway email-to-list + quarantine + reply threading, **Content Webhooks** (`content.*`/`media.*`/`schema.*` + HMAC), **outbound REST/OData/GraphQL connectors** + SSRF guard, Compose `mailpit` dev profile | Outbound mail queue verified with `mailpit`/sink; inbound MIME strips scripts & blocks malware/duplicates; `content.published` HMAC webhook fires; SSRF blocks `169.254.169.254` & `127.0.0.1` | `[ ]` |
| **4** | **4.2** | [11-ai-connectors-chatbot-and-app-builder.md](instructions/11-ai-connectors-chatbot-and-app-builder.md) | 8 AI providers (`OpenAI`, `Gemini`, `Bedrock`, `Groq`, `Grok`, `Claude`, `DeepSeek`, `Ollama`), quotas, skill prompt injection, permission-scoped chatbot + confirm, **`<iframe sandbox>` + `postMessage` apps**, synchronized Markdown context, **single-file offline `localStorage` mockup export** | All 8 provider adapters tested; quota `429` enforced; `Read` user AI mutation blocked (`403`); iframe parent cookie access throws `SecurityError`; exported `.html` persists offline in `localStorage` | `[ ]` |
| **5** | **5.1** | [12-testing-hardening-and-acceptance.md](instructions/12-testing-hardening-and-acceptance.md) | Full 4-DB Testcontainer matrix, DB portability instance-B mount test, full security/penetration suite, Playwright functional UX (site/list/library navigation, filtering/sorting/grouping/saved views) + 200%-zoom/video-fallback/`file://`-export tests, full **`docker compose` prod build, network perimeter & restart-recovery tests** | Zero failed release-gate tests; every required suite reports pass counts and the exact `dotnet test` command; any skip has a named approval and documented blocker; `docker compose -f docker/docker-compose.yml -f docker/docker-compose.prod.yml up` boots non-root with zero private ports exposed; all `Section 16` acceptance gates signed off | `[ ]` |

---

## 4. Parallelization & Merge Strategy

When delegating across multiple small-LLM workers or git worktrees:
1. **Wave 1 & Wave 2 MUST execute sequentially on `main` (or chained PRs)** because every later feature depends on `Domain`, `Data`, `Security`, `List/Library`, and `Contracts` interfaces.
2. **Wave 3 Parallel Split (Safe after Step 2.3 freezes `/api/v1/...` DTOs):**
   - **Worker A (`frontend/ui`):** Implements [08-pure-vuejs-headed-ui-and-templates.md](instructions/08-pure-vuejs-headed-ui-and-templates.md) inside `src/Intranet.Web/wwwroot/`.
   - **Worker B (`backend/jobs-search`):** Implements [09-search-realtime-jobs-and-sandbox.md](instructions/09-search-realtime-jobs-and-sandbox.md) inside `Intranet.Infrastructure`, `Intranet.Worker`, `Intranet.Sandbox`, and Hub controllers.
   - *Merge Checkpoint:* Verify SignalR Whiteboard hub events (`Worker B`) match the Vue Whiteboard client contract (`Worker A`), and Admin Job/Search UI calls match Step 3.2 routes.
3. **Wave 4 Parallel Split (Safe after Step 3.2):**
   - **Worker C (`integrations/mail-webhooks`):** Implements [10-smtp-inbound-email-and-connectors.md](instructions/10-smtp-inbound-email-and-connectors.md).
   - **Worker D (`ai/builder`):** Implements [11-ai-connectors-chatbot-and-app-builder.md](instructions/11-ai-connectors-chatbot-and-app-builder.md).
   - *Merge Checkpoint:* Both workers share `ISecretProvider`, `OutboxMessages`, `IAiUsage`/`AuditLogs`, and `Connector` admin endpoints — reconcile migrations before Wave 5.
4. **Contract/Migration Freeze Rule:**
   - Freeze route names, DTOs, status/error codes, and migration ownership before parallel work begins.
   - No worker may change a frozen contract or another worker's migration namespace; contract changes require an orchestrator-approved versioned amendment.
   - Reconcile provider migrations in each merge, run a full solution build, and run affected integration tests before the branch is merged.

---

## 5. Cross-Cutting Integration Checkpoints (Orchestrator Audit)

At the end of each Wave, the orchestrator must personally run or review these cross-cutting checks:

* **After Wave 1:** Inspect `migrations/` for all 4 providers (`postgres`, `sqlserver`, `mysql`, `sqlite`), confirm `DataProtectionKeys` and `DatabaseManagedAccounts` exist, verify zero plaintext secrets in repo files, and confirm `docker compose build web` + DB profiles start cleanly.
* **After Wave 2:** Verify `dotnet test` confirms `Draft` versions never appear on default `GET /api/v1/sites/{siteId}/lists/{listId}/items` or `libraries/.../items`, verify `/swagger/{environment}/swagger.json` has zero GraphQL/OData server routes, and verify `clamav` (`av` profile) integrates inside Compose.
* **After Wave 3:** Verify `git status` shows zero Node.js/npm artifacts, `Worker:Mode=InProcess` starts cleanly in Docker `web` on SQLite without locks, `Sandbox:Enabled=false` requires no extra container, `docker compose --profile scaleout --profile sandbox --profile search build` succeeds, and a user can effortlessly navigate sites -> subsites -> lists -> libraries, filter/sort/group data, save views, and share/preview items in the Vue UI.
* **After Wave 4:** Verify AI app iframe uses `sandbox="allow-scripts allow-forms"` (NO `allow-same-origin`), exported offline HTML works via `file://` in Playwright, SSRF guard blocks all RFC1918/loopback/metadata ranges, and `mailpit` (`mailpit` profile) passes Compose mail round-trip tests.
* **After Wave 5:** Sign off [12-testing-hardening-and-acceptance.md](instructions/12-testing-hardening-and-acceptance.md) only when all 4 acceptance areas (`Security`, `Content`, `AI`, `Operations`) and full Docker production Compose verification pass cleanly after the final edit.

---

## 6. Docker Packaging & Container Matrix (Mandatory Deliverables)

Docker is **not optional or deferred** — `docker/` must build and run end-to-end as each capability lands:

| Artifact / Service | Profile | Network | Purpose & Hard Requirements |
| :--- | :--- | :--- | :--- |
| `docker/Dockerfile.web` | default | `public_edge` + `private_backend` | Builds `Intranet.Web` + `wwwroot/` pure Vue assets (`0` Node.js/npm), runs non-root UID `10001`, `Worker:Mode=InProcess` default, healthcheck `/health/live` |
| `docker/Dockerfile.worker` | `scaleout` | `private_backend` | Optional standalone `Intranet.Worker` (`Worker:Mode=Dedicated`), non-root, no public ports |
| `docker/Dockerfile.sandbox` | `sandbox` | `sandbox_isolated` (`internal: true`) | Disabled by default; `read_only: true`, `cap_drop: ["ALL"]`, `no-new-privileges`, memory/CPU caps, no DB/Vault access |
| `docker/proxy/Caddyfile` (or Nginx) | default | `public_edge` | Terminates TLS (`80`/`443`), enforces `X-Forwarded-*` + AAM host rules, routes solely to `web:8080` |
| `postgres` / `mssql` / `mysql` | per provider | `private_backend` (`internal: true`) | Selectable via `Database:Provider` + `.env`; no public ports in `docker-compose.prod.yml` |
| `vault` / `opensearch` / `clamav` / `mailpit` | `vault`, `search`, `av`, `mailpit` | `private_backend` (`internal: true`) | Optional supporting containers wired with healthchecks and persistent volumes (`mailpit` in `docker-compose.dev.yml` only) |
| `docker/docker-compose.prod.yml` | `prod` | `public_edge` + `private_backend` | Disables direct host port bindings on DB/Search/Vault/AV/Worker/Sandbox; enforces restart policies and resource limits |
