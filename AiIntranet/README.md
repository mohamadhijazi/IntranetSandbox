# AI Intranet

AI Intranet is a governed, ASP.NET Core and pure Vue.js intranet application for organizations that need to manage sites, structured information, documents, collaboration, business applications, integrations, and AI-assisted work in one controlled environment. It combines headed browser experiences with REST APIs, WebDAV, database-provider abstraction, role-based access, and deployment options for local development or containerized environments.

## Initiative Video

> **YouTube video placeholder:** The initiative overview video will be added here after it is uploaded to YouTube.

## 🎬 Watch Demo

[![Watch ](https://img.youtube.com/vi/oMN04dQ9QEY/maxresdefault.jpg)](https://www.youtube.com/watch?v=oMN04dQ9QEY)


## Executive Business Summary

AI Intranet is a strategic workplace and information-management initiative designed to reduce dependence on disconnected intranet, document, spreadsheet, approval, and line-of-business tools. It gives employees a single governed workspace while allowing administrators and business teams to create sites, lists, libraries, templates, apps, workflows, integrations, and AI-assisted experiences without requiring every change to become a separate software project.

### Business capabilities

- **Centralized collaboration:** Sites and subsites organize teams, departments, projects, and shared business processes.
- **Structured business data:** Lists, columns, validation, views, publishing, translations, and versioning support operational records and controlled information.
- **Document management:** Document libraries provide folders, metadata, upload controls, file versions, WebDAV access, malware scanning, quotas, and Explorer integration.
- **Reusable solutions:** Starter templates, private templates, organization templates, capture, approval, and provisioning shorten delivery time for repeatable sites, lists, libraries, and applications.
- **Low-code application creation:** Business-created apps, custom fields, forms, collection views, and AI-assisted app generation help teams digitize processes without a separate frontend for every request.
- **Governed collaboration:** Permissions, groups, alternate access mappings, personal access tokens, audit records, retention, legal holds, and published/draft states support accountable use.
- **Integrated operations:** Connectors, webhooks, SMTP mail, scheduled jobs, search, realtime updates, and external authentication connect the intranet to existing systems.
- **AI assistance:** AI connectors, chatbot context, governed skills, quotas, usage tracking, and app-builder workflows support productivity while keeping provider access and usage visible to administrators.

### Why the initiative matters

The application creates a foundation for faster digital transformation, better knowledge discovery, consistent governance, and lower operational fragmentation. It can reduce duplicate data entry and custom development, improve traceability for important records, support distributed teams, and provide a controlled path for adopting AI. The value is not only a user-facing portal: the platform also gives leadership a reusable information architecture and administrators a single control plane for identity, authorization, data, integrations, jobs, security, and deployment.

## Technological Summary

AI Intranet uses a modular .NET 10 solution with ASP.NET Core hosting, application contracts, domain entities, data access, infrastructure services, security, providers, worker processing, and a pure Vue.js browser client. The web application exposes REST endpoints and SignalR realtime communication, while WebDAV provides Windows Explorer and compatible-client access.

### Technology capabilities

- **Modular architecture:** The solution separates API, application, contracts, domain, data, infrastructure, security, provider, worker, sandbox, and web concerns.
- **Headed and headless delivery:** The Vue.js UI supports browser interaction, while REST APIs and published app examples support external clients and automation.
- **Database-provider abstraction:** SQL Server, MySQL, PostgreSQL, and SQLite adapters isolate provider-specific SQL and migrations. Trial Compose projects can run MySQL, PostgreSQL, and SQLite side by side.
- **Authentication and authorization:** Local membership, external sign-in, OIDC, LDAP, managed accounts, groups, permission levels, PAT authentication, and cross-site governance support different identity models.
- **Content and application platform:** Sites, subsites, pages, lists, fields, views, libraries, templates, custom apps, skills, and published/draft content are managed through a common platform.
- **AI and integration services:** AI model gateways, quotas, usage tracking, governed skills, chatbot context, app generation, outbound connectors, webhooks, SMTP, and scheduled jobs support automated and external workflows.
- **Security and operations:** Correlation IDs, audit middleware, secret redaction, CSP, SSRF protection, malware scanning, credential rotation, vault integration, backups, readiness checks, retention, and error records support operational control.
- **Deployment flexibility:** Local HTTPS/HTTP profiles, Docker Compose, Caddy/Traefik, private networks, dedicated worker mode, optional OpenSearch, Vault, ClamAV, and sandbox services support development and production patterns.

The technology design favors extensibility and controlled change. Provider-specific behavior stays behind abstractions, while shared application contracts keep sites, content, security, jobs, integrations, and AI features consistent across deployments.

## Data and Infrastructure Summary

### Data capabilities

The application manages several connected data domains: identities and groups, sites and subsites, pages and templates, lists and dynamic schemas, list items and versions, libraries and file entries, document versions and metadata, permissions, custom apps, skills, connectors, jobs, mail queues, audit/error records, AI quotas/usage, translations/UI labels, and deployment configuration.

- **Controlled data lifecycle:** Draft/published states, version history, translation, validation, uniqueness, retention, legal holds, quota enforcement, and restore-oriented records protect the lifecycle of important information.
- **Schema flexibility:** Dynamic list fields and views support business-specific structures without rebuilding the application.
- **Document integrity:** File upload quarantine, bounded text extraction, malware scanning, chunk storage, metadata, and library policies protect uploaded content.
- **Governance:** Permission evaluation, cross-site grants, site collections, alternate access mappings, audit records, and PAT scopes control who can see or change data.
- **Data portability:** Database-provider abstraction, migrations, template capture/provisioning, backup export, and configuration services support movement and recovery patterns.

### Infrastructure capabilities

- **Containerized delivery:** Docker Compose provides development, trial, production, database, proxy, worker, and optional service patterns.
- **Database isolation:** Core and content databases can use provider-specific configuration, TLS, named volumes, and deployment-managed settings.
- **Worker processing:** The scheduler can run in-process for simple deployments or as a dedicated worker for scale-out and isolation.
- **Secrets and certificates:** Environment settings, database envelope secrets, HashiCorp Vault integration, master-key configuration, template signing keys, and TLS material protect sensitive deployment values.
- **Optional services:** OpenSearch, ClamAV, Vault, Mailpit, sandbox, and a separate worker can be enabled through Compose profiles when required.
- **Availability and observability:** Readiness checks, correlation IDs, audit logs, scheduler status, error records, queue status, and health endpoints support troubleshooting and operations.

The data and infrastructure model is important because the platform's business value depends on trustworthy records, recoverable configuration, controlled access, and predictable service behavior. The application is designed to keep database, secret, proxy, worker, search, malware, and vault responsibilities explicit so an organization can choose the level of isolation and resilience required by its environment.

## Current capabilities

- Sites, subsites, pages, navigation, departments, and site collections
- Lists, dynamic fields, validation, saved views, publishing, translations, versioning, and server-side lookup
- Document libraries, folders, metadata, batch upload, file versions, WebDAV, Windows Explorer mounting, malware scanning, quotas, and media streaming
- Templates for sites, subsites, lists, and libraries, including starter/private/organization templates, capture, approval, content inclusion, preview, and provisioning
- Custom apps, library-hosted apps, application frames, AI-assisted app generation, and app-builder workflows
- Permissions, groups, roles, cross-site grants, alternate access mappings, external sign-in, LDAP/OIDC, PATs, and audit controls
- Search, realtime updates, scheduled jobs, mail queues, connectors, webhooks, and outbound integration
- AI model gateways, chatbot context, governed skills, usage tracking, and quota enforcement
- Localization and UI labels, appearance preferences, themes, and entry-page customization
- Database configuration, migrations, backups, restore-oriented export, retention, legal holds, error records, readiness, and credential rotation
- Docker trial stacks for MySQL 8.4, PostgreSQL 16, and SQLite, with local HTTPS trust and independent named volumes

## Prerequisites

- Windows 10/11 or a compatible development environment
- .NET SDK 10
- Docker Desktop for Docker runs
- Optional: Visual Studio or VS Code

Restore and verify the solution:

```powershell
dotnet restore Intranet.sln
dotnet build Intranet.sln --no-restore
```

## Run locally over HTTPS

The development HTTPS profile listens on:

- HTTPS: `https://localhost`
- HTTP: `http://localhost:5271`

Trust the local development certificate:

```powershell
dotnet dev-certs https --trust
dotnet dev-certs https --check --trust
```

Start the web application using the HTTPS profile:

```powershell
dotnet run --project src\Intranet.Web\Intranet.Web.csproj --launch-profile https
```

Open:

```text
https://localhost
```

HTTPS is required for WebDAV and Windows Explorer mounting.

## Run locally over HTTP

Start the HTTP profile:

```powershell
dotnet run --project src\Intranet.Web\Intranet.Web.csproj --launch-profile http
```

Open:

```text
http://localhost:5271
```

The HTTP profile is intended only for development and browser/API testing. WebDAV rejects plain HTTP by design.

To run without a launch profile:

```powershell
$env:ASPNETCORE_URLS="http://localhost:5271"
dotnet run --project src\Intranet.Web\Intranet.Web.csproj --no-launch-profile
```

Remove the environment variable in a later PowerShell session if needed:

```powershell
Remove-Item Env:ASPNETCORE_URLS
```

## Document library HTML

Open a standalone `.html` or `.htm` file by clicking its name in any document library. The browser uses the file's folder as the base for relative links. For example, upload these three files together as `index.html`, `styles.css` and `app.js`. Put this markup in `index.html`.

```html
<link rel="stylesheet" href="./styles.css">
<p id="user"></p>
<script src="./app.js" defer></script>
```

In `styles.css`, try `#user { color: teal; }`. In `app.js`, fetch the signed-in user's name.

```js
fetch("/api/v1/auth/me")
  .then(response => response.json())
  .then(user => { document.querySelector("#user").textContent = user.name; });
```

Inline scripts, inline styles and JavaScript modules also work. Use the same scheme, host and port for assets and API requests. Writes still require the [CSRF token](VIBE_CODER_REST_GUIDE.md) and the viewer's normal permissions.

Publish all referenced files for readers. A relative link prefers the published asset. Add `?preview=true` to a script or stylesheet URL to test its latest draft when a published version exists. If your installation has a custom upload policy, check that it allows the extensions you use (`.html`, `.htm`, `.js`, `.mjs`, `.css`).

**Security** — Development and the local SQLite, MySQL and PostgreSQL trials enable `LibraryHtml__TrustedSameOrigin=true`. This applies to every document library, including previews, subsites and nested folders. Anyone who can upload or edit HTML or its scripts can act as a reader who opens that page. Use only trusted contributors. Other deployments default to isolated HTML. Set this environment variable on the web service and restart it to enable (`true`) or disable (`false`) same-origin access. Generated custom apps still use the separate `IntranetApp` sandbox. The **Download** action saves files to disk.

## Run with Docker

For prebuilt images, download the [v1.0.0.1 container release](https://github.com/mohamadhijazi/IntranetSandbox/releases/tag/v1.0.0.1) and follow the [container guide](docker/RELEASE.md). For an existing stack, follow the [Windows](docker/RELEASE.md#windows) or [Linux](docker/RELEASE.md#linux) certificate steps from the directory containing the Compose files.

### Try MySQL, PostgreSQL and SQLite side by side

Use Docker Desktop in Linux container mode. From the `AiIntranet` directory on Windows, start one or all of the following independent Compose projects.

| Database | Setup URL | PowerShell command | Compose file |
| --- | --- | --- | --- |
| MySQL 8.4 | [localhost:7443](https://localhost:7443/setup) | `.\docker\Trial.ps1 mysql -TrustLocalCertificate` | [MySQL](docker/docker-compose.mysql.yml) |
| PostgreSQL 16 | [localhost:7444](https://localhost:7444/setup) | `.\docker\Trial.ps1 postgres -TrustLocalCertificate` | [PostgreSQL](docker/docker-compose.postgres.yml) |
| SQLite | [localhost:7445](https://localhost:7445/setup) | `.\docker\Trial.ps1 sqlite -TrustLocalCertificate` | [SQLite](docker/docker-compose.sqlite.yml) |

```powershell
.\docker\Trial.ps1 all -TrustLocalCertificate
.\docker\Trial.ps1 all Status
.\docker\Trial.ps1 mysql Logs
.\docker\Trial.ps1 all Stop
```

Each project selects and migrates its own database. Open its setup URL to choose authentication and create its first administrator. Local membership is the default. You can sign in to all three at once. To change a port, set `MYSQL_HTTPS_PORT`, `POSTGRES_HTTPS_PORT` or `SQLITE_HTTPS_PORT` before starting. Register external sign-in callbacks using the matching HTTPS port.

Only the HTTPS app port is published on loopback. Kestrel handles WebDAV directly, including discovery at the server root, the original port, authorization headers and MOVE/COPY destinations. Server databases are private and the app verifies their TLS certificates. SQLite and background work run in the web container.

**Windows certificate trust** — The optional `-TrustLocalCertificate` switch imports each stack's public localhost certificate into the current user's trusted root store. Its private key stays in Docker. Accept the Windows prompt only for your own local stack. The script prints the thumbprint so you can remove that certificate in `certmgr.msc` when retiring the stack. Repeat the import after certificate renewal or volume replacement. Omitting the switch leaves the Windows trust store unchanged.

**File Explorer** — Ensure the Windows WebClient service is available and running. In the library, choose **Open in File Explorer**, generate a token on that same installation, and copy the full Explorer path. Use your sign-in name and the token as the password. Select write access for uploads, moves and deletion. A browser's certificate exception does not establish Windows trust. For example, a MySQL library under the home site uses a path of this form.

```text
\\localhost@SSL@7443\DavWWWRoot\webdav\sites\home\libraries\documents
```

Use the exact path shown for your site, including any `subsites` segments. Use the corresponding port and token for each stack. Existing permissions, draft visibility and upload policies still apply.

**Persistence** — The offline initializer generates random database passwords, the vault master key, template signing key and TLS material in project-specific named volumes. The initializer exits after preparing them. Stop preserves those volumes. Keep `web_keys`, `app_data` and, where present, `db_keys` and `db_data` together. Removing volumes with `down -v` can permanently destroy data or access to encrypted values. These stacks are for local trials only.

For direct Compose use, substitute the required provider file in both commands. Each trial file stands alone and needs no `.env` file. If you manage trust manually, copy the public certificate with `docker compose -f docker/docker-compose.sqlite.yml cp web:/run/intranet/localhost.cer ./sqlite-localhost.cer`.

```powershell
docker compose -f docker/docker-compose.sqlite.yml up --build -d
docker compose -f docker/docker-compose.sqlite.yml down
```

### Base deployment

The base Compose file uses Caddy and serves the application internally on port `8080`. The development override uses Traefik and exposes HTTP development ports.

Copy the environment template:

```powershell
Copy-Item docker\.env.example docker\.env
```

Set at least `SECRETS_MASTER_KEY` and `TEMPLATE_SIGNING_KEY` in `docker\.env`. The configured values must be suitable for the deployment environment and must not be committed.

Start the default Docker stack:

```powershell
docker compose --env-file docker\.env -f docker\docker-compose.yml up --build -d
```

Default access:

```text
http://localhost
```

The Caddy container provides HTTPS when a production DNS hostname and certificate conditions are available.

### Development Docker stack

The development override starts the Traefik reverse proxy and the web application:

```powershell
docker compose --env-file docker\.env `
  -f docker\docker-compose.yml `
  -f docker\docker-compose.dev.yml `
  up --build -d
```

Defaults:

- Proxy: `http://localhost:8080`
- Direct web container: `http://localhost:8081`
- Mailpit UI: `http://localhost:8025` when using the `mailpit` profile

Optional Mailpit:

```powershell
docker compose --env-file docker\.env `
  -f docker\docker-compose.yml `
  -f docker\docker-compose.dev.yml `
  --profile mailpit up --build -d
```

Stop the stack:

```powershell
docker compose -f docker\docker-compose.yml -f docker\docker-compose.dev.yml down
```

### Production Docker stack

Set a public production hostname:

```powershell
$env:SITE_ADDRESS="intranet.example.com"
```

Start the production overrides:

```powershell
docker compose --env-file docker\.env `
  -f docker\docker-compose.yml `
  -f docker\docker-compose.prod.yml `
  up --build -d
```

Production ports:

- `80`: HTTP
- `443`: HTTPS

Database, search, Vault, malware scanning, worker, and sandbox services should use Docker profiles and private networks. Do not publish their ports to the host.

Example optional services:

```powershell
docker compose --env-file docker\.env `
  -f docker\docker-compose.yml `
  -f docker\docker-compose.prod.yml `
  --profile av --profile search --profile vault up --build -d
```

## Scheduled jobs

Open a site or subsite and select **Scheduled jobs**. Members with Create permission can use **New job** to set a UTC cron expression, an interval in minutes, or a one-time run. For example, `0 9 * * MON-FRI` runs at 09:00 UTC on weekdays. The owner can run, pause, resume, cancel, retry and delete jobs and review their last 50 runs. A manual run leaves future occurrences in place. A one-time job completes when its scheduled occurrence runs.

Global administrators can open **Admin → Scheduled jobs across sites** to inspect definitions, approve pending AI prompts, and control all users' schedules. Disabling a job blocks owner resumption until an admin enables it again. Pause or disable prevents future starts. Use Cancel for an active or queued run. Cancellation is cooperative and cannot undo a committed draft or a queued message.

The default `Worker:Mode=InProcess` runs the scheduler in the web host after setup. The scheduler polls every 10 seconds, takes a database lease, and records a claim before calling the action. Several missed occurrences become one run. A run gets five minutes before cancellation. After a worker crash, an expired ten-minute claim is recorded as failed. Check the target before retrying an interrupted run. Failures appear in the history and dead-letter API. The next recurring occurrence stays scheduled.

For a separate worker, configure both processes with the same core database, secret settings and provider configuration. Set `Worker__Mode=Dedicated` on the web host and run `dotnet run --project src/Intranet.Worker`. If using a saved database configuration, set the same absolute `Database__DataDirectory` on both. Complete web setup first. With Compose, set `WORKER_MODE=Dedicated` and include `--profile scaleout` when starting the stack. Keep the worker running for jobs to execute.

The admin screen and `GET /api/v1/admin/jobs/status` show the last successful scheduler check. The worker records this once per minute. After two minutes without a check, verify the worker is running and connected to the same core database.

Email requires configured SMTP for delivery. The scheduler records queue acceptance and the mail queue tracks delivery. AI requires an enabled provider and quota. The Compose worker runs on the internal backend network. Make sure the configured services are reachable from that network. See the [API and published app examples](VIBE_CODER_REST_GUIDE.md#scheduled-jobs).

## WebDAV and Windows Explorer

WebDAV requires HTTPS and a scoped Personal Access Token (PAT).

1. Start the application over HTTPS.
2. Sign in to the intranet.
3. In the library, choose **Open in File Explorer → Create site token**. Choose read access or allow changes.
4. Copy the full PAT and use it as the password when Windows prompts you.
5. Start the Windows WebClient service:

```powershell
net start webclient
```

Enable Basic authentication for TLS/SSL hosts when required:

```powershell
Set-ItemProperty `
  -Path "HKLM:\SYSTEM\CurrentControlSet\Services\WebClient\Parameters" `
  -Name BasicAuthLevel -Type DWord -Value 1
Restart-Service WebClient
```

Use **Copy Explorer path** to open the library directly, or map the root in PowerShell. Replace `YOUR_USERNAME` with your intranet sign-in name.

```powershell
net use Z: "\\localhost@SSL\DavWWWRoot\explorer" * /user:YOUR_USERNAME /persistent:no
```

An example library path:

```text
Z:\sites\test\subsites\sub1\subsites\sub2\libraries\content
```

Windows consumes `DavWWWRoot` and sends requests to `/explorer`. Existing `DavWWWRoot\webdav` mappings still work. Other WebDAV clients can keep using `/webdav`.

To test the same Explorer mount over HTTPS, run this command and enter the PAT at the prompt.

```powershell
curl.exe -i -X PROPFIND -H "Depth: 1" -u YOUR_USERNAME "https://localhost/explorer"
```

Check the server log for `ExplorerMiddleware` and use the `X-Correlation-Id` header to trace an individual request. A normal mount starts with `OPTIONS 200`, then `PROPFIND 401` for the Basic challenge and `PROPFIND 207` after authentication.

- Repeated 401 responses indicate missing or rejected credentials. Check `BasicPatAuthenticationHandler` and `PersonalAccessTokenValidator` for the reason. `ExplorerBasic` identifies Windows requests and `WebDavBasic` identifies direct WebDAV requests.
- A 403 can indicate HTTP, a scope restriction or a permission denial.
- If Windows reports error 67 after a 207, check the XML listing, especially that `creationdate` uses whole UTC seconds.

To disconnect this mapping before reconnecting with a replacement PAT, run

```powershell
net use Z: /delete
```

## Testing

Run unit tests:

```powershell
dotnet test tests\Intranet.Tests.Unit\Intranet.Tests.Unit.csproj
```

Run integration tests:

```powershell
dotnet test tests\Intranet.Tests.Integration\Intranet.Tests.Integration.csproj
```

Run end-to-end tests:

```powershell
dotnet test tests\Intranet.Tests.E2E\Intranet.Tests.E2E.csproj
```

## Remaining implementation work

The consolidated review of missing and incorrectly implemented requirements is:

- [Missing points review](reports/missing-points-review.md)

The current consolidated review is the source of truth for unfinished or partially implemented requirements. Primary areas listed there include:

- Complete site, subsite, list, and library settings APIs and UI
- Complete template export/restore for schemas, permissions, skills, apps, and content
- Complete backup restore and recovery validation
- Complete HTTPS/HSTS and AAM activation validation
- Complete list/library quota enforcement and retention actions
- Complete skill draft approval and isolation
- Complete list/library version history, compare, restore, and settings
- Complete public published-read behavior
- Complete WebDAV lock/credential compatibility verification

Because the repository is actively developed, review the linked report and the current code before describing a feature as production-complete.

Requirements and implementation instructions:

- [Solution guardrails](instructions/00-guardrails-and-contracts.md)
- [Activity 04: Sites, templates, and governance](instructions/04-sites-templates-and-governance.md)
- [Libraries, media, and WebDAV](instructions/06-libraries-media-streaming-and-explorer.md)
- [Testing and acceptance](instructions/12-testing-hardening-and-acceptance.md)
