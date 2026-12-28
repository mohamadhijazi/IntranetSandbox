# AI Intranet & Hybrid CMS — Small-LLM Vibe-Coding Instructions

This folder breaks down [requirements.html](../requirements.html) and [technical-design.html](../technical-design.html) into **12 sequential, self-contained activity playbooks** engineered specifically for **small LLMs** (limited context windows, single-step focus, strict guardrails).

## How to Use With a Small LLM

1. **Never pass the entire HTML specification or all instruction files at once.**
2. For each session, give the model **only two instruction files** (plus the specific source files it is editing):
   - Always include: `instructions/00-guardrails-and-contracts.md`
   - Current activity: `instructions/NN-<activity>.md`
3. Complete activities **in strict numeric order (`01` → `12`)**. Do not start the next activity until every **Verification Gate** check in the current file passes (`dotnet build`, `dotnet test`, and behavior checks).
4. Within any activity, tell the LLM to complete **one numbered task block at a time**, run `dotnet build` / `dotnet test`, and stop if anything fails rather than guessing or changing contracts.

### Copy-Paste Session Prompt for Small LLMs

```text
You are implementing Activity <NN> of the AI Intranet Hybrid CMS platform.
Read ONLY:
1. instructions/00-guardrails-and-contracts.md
2. instructions/<NN-file>.md

Follow every DO and DO NOT rule strictly. Implement ONLY Task <X> right now.
Do NOT invent packages outside the allowed stack (no Node.js/npm, no HotChocolate/OData servers, no local disk user storage).
After writing code, run `dotnet build` and the relevant tests, and report exact outputs.
```

---

## Activity Execution Map & Requirement Coverage

| Order | Activity File | Primary Scope | Covered Requirements & Design Sections |
| :--- | :--- | :--- | :--- |
| **0** | [00-guardrails-and-contracts.md](00-guardrails-and-contracts.md) | Architecture rules, forbidden tech, naming, error envelope, project refs | `AP-01`–`AP-06`, `TC-01`–`TC-09`, `td-18` |
| **1** | [01-solution-foundation-and-docker.md](01-solution-foundation-and-docker.md) | `.sln`, 14 projects, DI, correlation IDs, DB error logging, Docker, `InProcess` host | `PF-01`, `SP-05`, `TR-01`, `TR-04`, `TR-08`, `td-4`, `td-11`, `td-12`, `td-18` |
| **2** | [02-database-abstraction-and-providers.md](02-database-abstraction-and-providers.md) | Postgres/SQL Server/MySQL/SQLite, EF+Dapper, WAL write-gate, DataProtection, `FileChunks`, outbox | `PF-03`, `PF-04`, `ST-03`, `ST-04`, `TR-02`, `TR-05`, `td-6` |
| **3** | [03-identity-auth-and-permissions.md](03-identity-auth-and-permissions.md) | Identity, OIDC/OAuth/SAML/LDAP/AD, 4 site groups, ACL inheritance, cross-site grants, PATs, Vault, DB credential rotation | `AA-01`–`AA-07`, `SA-01`–`SA-03`, `XS-01`–`XS-04`, `SP-02`, `SP-03`, `td-7` |
| **4** | [04-sites-templates-and-governance.md](04-sites-templates-and-governance.md) | `/sites/`, subsites, AAM host/TLS routing, templates export/import, Markdown skills, retention, quotas, backups | `ST-01`–`ST-09`, `AD-01`, `AD-05`, `AD-07`–`AD-09`, `SP-04` |
| **5** | [05-hybrid-cms-lists-fields-and-versioning.md](05-hybrid-cms-lists-fields-and-versioning.md) | Dynamic lists, all 15+ CMS field types, batched `.NET` lookup joins, major/minor draft/publish/preview versioning | `LL-01`, `LL-03`–`LL-06`, `LL-09`, `LL-12`, `TC-02`, `td-6`, `td-14` |
| **6** | [06-libraries-media-streaming-and-explorer.md](06-libraries-media-streaming-and-explorer.md) | Chunked BLOB libraries, blacklist/AV hook, `Range` video streaming + lazy-download fallback, WebDAV/Explorer | `LL-01`–`LL-03`, `LL-07`, `LL-08`, `LL-10`, `LL-14`, `SP-01`, `TR-05`, `TR-09` |
| **7** | [07-rest-swagger-headless-delivery-and-i18n.md](07-rest-swagger-headless-delivery-and-i18n.md) | Headed+headless REST API, Swagger envs, `?preview=true`, `?locale=` fallback, ETag/CORS, rate limits, API audits | `PF-06`–`PF-08`, `API-01`–`API-06`, `TC-03`, `TR-03`, `TR-10`, `td-8`, `td-14` |
| **8** | [08-pure-vuejs-headed-ui-and-templates.md](08-pure-vuejs-headed-ui-and-templates.md) | Zero-Node/npm Vue 3 (`importmap`), vendored JS/CSS, responsive mobile-first UI, studios, admin UI, all 10 site templates | `PF-02`, `PF-05`, `LL-11`–`LL-13`, `ST-09`, `TC-01`, `NFR-01` |
| **9** | [09-search-realtime-jobs-and-sandbox.md](09-search-realtime-jobs-and-sandbox.md) | Permission-trimmed search + extraction, SignalR hubs, `InProcess`/dedicated cron jobs + DB leases, optional `Sandbox` | `RT-01`–`RT-06`, `TC-05`, `TR-07`, `TR-11`, `td-10` |
| **10** | [10-smtp-inbound-email-and-connectors.md](10-smtp-inbound-email-and-connectors.md) | Outbound/inbound SMTP/IMAP email-to-list, Content Webhooks (`content.*`/`media.*`/`schema.*`), outbound REST/OData/GraphQL | `SMTP-01`–`SMTP-16`, `CN-02`–`CN-04`, `TC-04`, `TC-06`, `TC-08`, `TR-06`, `td-8` |
| **11** | [11-ai-connectors-chatbot-and-app-builder.md](11-ai-connectors-chatbot-and-app-builder.md) | 8 LLM adapters, quotas, skill prompts, AI chatbot, `<iframe sandbox>` app runner, single-file `localStorage` mockup export | `CN-01`, `AI-01`–`AI-09`, `AD-02`–`AD-04`, `td-9` |
| **12** | [12-testing-hardening-and-acceptance.md](12-testing-hardening-and-acceptance.md) | Unit, multi-DB integration, security/draft-leak/XSS/SSRF tests, E2E browser/200%-zoom tests, acceptance gate | `SP-01`–`SP-05`, `TC-09`, `Section 16`, `td-15` |
