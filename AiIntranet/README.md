# AI Intranet

AI Intranet is an ASP.NET Core and pure Vue.js intranet platform. It includes sites and subsites, lists and document libraries, permissions, versioning, WebDAV, alternate access mappings, templates, backups, search, jobs, and AI integration.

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

## Run with Docker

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

Primary remaining areas:

- Complete site, subsite, list, and library settings APIs and UI
- Complete template export/restore for schemas, permissions, skills, apps, and content
- Complete backup restore and recovery validation
- Complete HTTPS/HSTS and AAM activation validation
- Complete list/library quota enforcement and retention actions
- Complete skill draft approval and isolation
- Complete list/library version history, compare, restore, and settings
- Complete public published-read behavior
- Complete WebDAV lock/credential compatibility verification

Requirements and implementation instructions:

- [Solution guardrails](instructions/00-guardrails-and-contracts.md)
- [Activity 04: Sites, templates, and governance](instructions/04-sites-templates-and-governance.md)
- [Libraries, media, and WebDAV](instructions/06-libraries-media-streaming-and-explorer.md)
- [Testing and acceptance](instructions/12-testing-hardening-and-acceptance.md)
