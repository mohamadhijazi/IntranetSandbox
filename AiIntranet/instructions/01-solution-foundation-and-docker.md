# Activity 01: Solution Foundation, Observability & Docker

**Requirements Covered:** `PF-01`, `SP-05`, `TR-01`, `TR-04`, `TR-08`, `td-4`, `td-11`, `td-12`, `td-18`  
**Prerequisites:** Empty or initialized git repository; `.NET LTS SDK` (`.NET 8` or `.NET 10` LTS) installed.

---

## Goal
Create the multi-project solution structure, enforce Clean Architecture dependency boundaries, wire correlation IDs, structured logging, database error capture, health checks, default `InProcess` worker hosting, and reproducible non-root Docker images.

---

## Task 1: Create Repository Layout & Solution Projects

Create the exact folder & project structure:

```text
Intranet.sln
src/
  Intranet.Contracts/        (Class library)
  Intranet.Domain/           (Class library - ZERO external NuGet dependencies)
  Intranet.Application/      (Class library -> Domain, Contracts)
  Intranet.Data/             (Class library -> Domain, Application, Contracts)
  Intranet.Providers/        (Class library -> Data, Domain, Contracts)
  Intranet.Security/         (Class library -> Application, Domain, Contracts)
  Intranet.Infrastructure/   (Class library -> Application, Domain, Contracts)
  Intranet.Worker/           (Class library / worker host -> Application, Contracts)
  Intranet.Api/              (Class library -> Application, Contracts, Security)
  Intranet.Web/              (ASP.NET Core Web App -> Api, Application, Data, Providers, Infrastructure, Security, Worker)
  Intranet.Sandbox/          (Optional console/worker host -> Contracts)
tests/
  Intranet.Tests.Unit/
  Intranet.Tests.Integration/
  Intranet.Tests.E2E/
migrations/
docker/
docs/
```

1. Add a root `Directory.Build.props` enabling `<TargetFramework>net8.0</TargetFramework>` (or chosen `.NET LTS`), `<Nullable>enable</Nullable>`, `<ImplicitUsings>enable</ImplicitUsings>`, and `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`.
2. Add an `ArchitectureTests` unit test in `Intranet.Tests.Unit` using reflection on loaded assemblies to assert:
   - `Intranet.Domain` references NO ASP.NET Core, EF Core, Dapper, MailKit, or `Intranet.Data`/`Infrastructure` assemblies.
   - `Intranet.Application` does NOT reference `Intranet.Web`, `Intranet.Data`, `Intranet.Infrastructure`, or `Intranet.Providers`.

---

## Task 2: Correlation ID, Secret Redaction & Safe Error Middleware

1. In `Intranet.Contracts`, define `ApiProblemDetails` and `ErrorCodes` constants (`VALIDATION_ERROR`, `UNAUTHORIZED`, `FORBIDDEN`, `NOT_FOUND`, `CONFLICT`, `QUOTA_EXCEEDED`, `RATE_LIMITED`, `INTERNAL_ERROR`).
2. In `Intranet.Web`, implement `CorrelationIdMiddleware`:
   - Read incoming `X-Correlation-Id` (validate alphanumeric/hyphen length <= 64, else generate `Guid.NewGuid().ToString("N")`).
   - Attach to `HttpContext.TraceIdentifier`, response header `X-Correlation-Id`, and `ILogger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id })`.
3. Implement `GlobalExceptionMiddleware` + `IErrorRecordStore`:
   - **Never** expose exception messages, stack traces, file paths, SQL queries, or provider names to HTTP callers. Always return generic `application/problem+json` with `correlationId` and `status`.
   - Classify exception into severity/category (`Auth`, `Database`, `ExternalConnector`, `AI`, `Validation`, `Unhandled`), compute stack fingerprint (SHA-256 of normalized stack frames), **redact secrets** (passwords, Bearer tokens, connection strings, API keys), and persist to `ErrorRecords` table in the core database via `IErrorRecordStore`.
   - Add an admin-only endpoint stub `/api/v1/admin/errors` (implemented fully in Activity 07) to retrieve `ErrorRecords` by `correlationId` or date range.

---

## Task 3: Worker Host Mode (`InProcess` Default vs. `Dedicated`)

1. Bind `WorkerOptions` from configuration (`Worker:Mode` = `"InProcess"` default or `"Dedicated"`):
   - When `InProcess`, `Intranet.Web/Program.cs` registers all `Intranet.Worker` `IHostedService` registrations inside the web app.
   - When `Dedicated`, `Intranet.Web` skips registering background workers, and `Intranet.Worker` runs as a standalone .NET Generic Host process.
   - **Why:** Prevents SQLite multi-process `SQLITE_BUSY` file locks and keeps single-container deployments simple.

---

## Task 4: Health Checks & Telemetry Baseline

1. Map `/health/live` (process alive, no external calls, returns `200`) and `/health/ready` (checks database connection, configured search/Vault/SMTP health if enabled).
2. Add OpenTelemetry or standard ASP.NET Core structured console JSON logging (`Logging:Console:FormatterName=json`) with custom secret-redacting log processor.
3. Configure Forwarded Headers middleware (`X-Forwarded-For`, `X-Forwarded-Proto`, `X-Forwarded-Host`) behind reverse proxy.

---

## Task 5: Production-Ready Dockerfiles, Reverse Proxy & Compose Profiles

Create full, runnable container infrastructure in `docker/` (maintained and verified in every subsequent wave):

```text
docker/
  Dockerfile.web           (Intranet.Web + InProcess workers + wwwroot/ pure Vue assets)
  Dockerfile.worker        (Intranet.Worker standalone host for scaleout profile)
  Dockerfile.sandbox       (Intranet.Sandbox minimal isolated worker)
  proxy/
    Caddyfile              (or nginx.conf: TLS termination, X-Forwarded-* headers, Host/AAM forwarding)
  docker-compose.yml       (base services, networks, volumes, healthchecks)
  docker-compose.dev.yml   (local dev overrides + Mailpit + dev ports on localhost)
  docker-compose.prod.yml  (strict TLS, read-only/resource limits, no DB/admin port exposure)
  .env.example             (all required env vars with safe non-secret placeholders)
```

1. **`docker/Dockerfile.web`:**
   - Multi-stage build using official `mcr.microsoft.com/dotnet/sdk:8.0` -> `mcr.microsoft.com/dotnet/aspnet:8.0`.
   - **NO Node.js, NO npm** installed in any stage; copy `src/Intranet.Web/wwwroot/` directly into runtime image.
   - Run as non-root user (`USER app` / UID `10001`), bind `ASPNETCORE_URLS=http://+:8080`, `HEALTHCHECK` calling `/health/live`.
2. **`docker/Dockerfile.worker` & `docker/Dockerfile.sandbox`:**
   - `Dockerfile.worker`: non-root `.NET` runtime image running `Intranet.Worker` (`profiles: ["scaleout"]`).
   - `Dockerfile.sandbox`: minimal non-root `.NET` runtime image (`profiles: ["sandbox"]`, `read_only: true`, `cap_drop: ["ALL"]`, `security_opt: ["no-new-privileges:true"]`, CPU/RAM limits, zero DB/Vault volumes/env).
3. **`docker/docker-compose.yml` Networks & Profiles (`TC-09`, `TR-10`):**
   - **`public_edge` network:** connects only `reverse-proxy` (ports `80`/`443`) and `web` (`expose: ["8080"]`, NOT published to public host in prod).
   - **`private_backend` network (`internal: true`):** connects `web` + selectable profiles (`postgres`, `mssql`, `mysql`, `scaleout` worker, `search` OpenSearch, `av` ClamAV, `vault`, `mailpit` in dev). **NO public host ports** on DB, Search, Vault, ClamAV, Mail, or Worker in prod.
   - **`sandbox_isolated` network (`internal: true`):** isolates `sandbox` from `private_backend` and internet egress.
   - **No secrets hardcoded** in Dockerfiles or Compose; inject via `.env` / Vault.

---

## Verification Gate (Must Pass Before Activity 02)

- [ ] `dotnet build Intranet.sln` succeeds with zero warnings.
- [ ] `dotnet test tests/Intranet.Tests.Unit` passes `ArchitectureTests` (Domain purity verified) and `GlobalExceptionMiddleware` tests (verifying generic client output + DB error record persistence + secret redaction).
- [ ] `docker compose -f docker/docker-compose.yml config` validates cleanly with zero syntax/env errors across profiles (`postgres`, `mssql`, `mysql`, `scaleout`, `sandbox`).
- [ ] `docker compose -f docker/docker-compose.yml build web` succeeds without Node.js/npm, container runs as non-root UID `10001`, and `docker compose up -d web` returns `200 OK` on `/health/live` with `X-Correlation-Id`.
