# Activity 11: AI Providers, Quotas, Chatbot & Sandboxed App Builder + Offline Export

**Requirements Covered:** `CN-01`, `AI-01`–`AI-09`, `AD-02`–`AD-04`, `td-9`  
**Prerequisites:** Activity 10 passing.

---

## Goal
Integrate all 8 AI provider connectors behind Vault-backed credentials and usage quotas, inject governed Markdown skills into AI prompts, build the permission-safe AI Chatbot and pure-HTML/JS/Vue App Builder executing inside **isolated sandboxed iframes**, keep synchronized app Markdown docs, and implement **single-file offline `localStorage` mockup export** exclusively for exported AI apps.

---

## Task 1: Unified AI Provider Layer (`CN-01`, `AD-02`)

Define `IAiModelGateway` in `Intranet.Application` and implement `IAiProviderAdapter` in `Intranet.Infrastructure` (credentials read strictly from `ISecretProvider`):
1. **OpenAI-Compatible Adapter (`OpenAiCompatibleAdapter`):** Handles **OpenAI**, **Groq**, **Grok (xAI)**, **DeepSeek**, and **Ollama** via configurable base URL, endpoint flavor, model allowlist, and headers.
2. **Anthropic Claude Adapter:** Messages API (`x-api-key`, `anthropic-version`).
3. **Google Gemini Adapter:** Gemini `generateContent` / `streamGenerateContent`.
4. **Amazon Bedrock Adapter:** AWS SigV4 signed `Converse` API (credentials in Vault).
5. **Security Rule:** Browser clients NEVER call LLM providers directly and NEVER see provider API keys or raw upstream error payloads.

---

## Task 2: AI Usage Quotas & Reporting (`AD-03`, `AD-04`)

1. Table `AiUsageRecords` (`Id`, `UserId`, `GroupIdsJson`, `SiteId`, `Provider`, `Model`, `PromptTokens`, `CompletionTokens`, `EstimatedCostUsd`, `Outcome`, `CorrelationId`, `CreatedUtc`).
2. Table `AiQuotas` (configurable per `User` or `Group`, window `Daily | Weekly | Monthly`, `MaxRequests`, `MaxTokens`, `MaxCostUsd`).
3. Enforce quota BEFORE dispatching upstream LLM calls (`429` `QUOTA_EXCEEDED` when exhausted).
4. Expose `/api/v1/ai/usage/me` (user's own current + historical consumption) and `/api/v1/admin/ai/usage` (org, group, site, user, provider breakdown).

---

## Task 3: Governed Prompt Assembly & Chatbot Actions (`AI-01`–`AI-03`, `AI-05`, `AI-08`)

Build `AiOrchestratorService`:
1. **Skill Context Loading (`AI-02`, `AI-03`):**
   - Load ONLY **`Published`** `SkillDocument` records: `Global Technical & Security Skills` (mandatory system constraints) -> `SiteCollection` -> `Subsite` -> `App` reference Markdown.
   - Apply prompt-injection boundaries (delimit untrusted user/list data inside structured tags and forbid overriding system security/skill policies).
2. **Permission-Scoped Tool Calling:**
   - Chatbot executes tools (list/library creation, column/view creation, item CRUD, search, scheduled job or connector setup) **through `Intranet.Application` services impersonating the requesting user's `ClaimsPrincipal`**.
   - Chatbot MUST NEVER modify infrastructure, database credentials, security policies, or cross-site permissions outside approved user rights (`AI-08`).
   - Require explicit **Plan & Confirm** user confirmation in the chat UI before executing schema changes, deletions, or job/webhook creation.

---

## Task 4: Safe Client-Side App Builder & Isolated Sandbox Execution (`AI-04`, `AI-06`, `AI-07`)

1. **Generated App Constraints (`AI-04`):**
   - Output pure HTML, CSS, vanilla JS, or vendored Vue.js browser assets (NO Node.js, NO npm, NO external unapproved CDN URLs).
   - Server-side `GeneratedAppValidator` checks generated HTML/JS before saving draft: rejects inline `<script>` tags referencing `document.cookie`, `window.parent.localStorage`, `eval()`, external unapproved domains, or raw credential patterns.
2. **Storage & Synchronized Markdown Context (`AI-06`, `AI-07`):**
   - Store generated apps in the subsite's Apps/Library storage (with `Draft` / `Published` versions).
   - Automatically generate and update `app-reference.md` and `app-context.md` in the subsite library every time the app is created or modified.
3. **Runtime Sandbox Isolation (MANDATORY):**
   - Render both draft previews and published custom apps inside:
     ```html
     <iframe sandbox="allow-scripts allow-forms" referrerpolicy="no-referrer" srcdoc="..."></iframe>
     ```
     (NO `allow-same-origin` — or host on a separate isolated origin — so custom app JavaScript CANNOT access main intranet cookies, CSRF tokens, or `localStorage`).
   - Provide a lightweight `IntranetApp` JS SDK injected into the iframe that communicates with the host Vue shell via `window.parent.postMessage(...)`; the host verifies `event.source`, validates requested action against the user's permissions, and calls `/api/v1/...` on the app's behalf.

---

## Task 5: Portable Single-File Offline `localStorage` Mockup Export (`AI-09`)

1. **Scope Rule:** Applies **ONLY** to exported business-created AI apps — never to the main intranet portal.
2. **Single-File Export Package (`ExportAppMockupAsync`):**
   - Bundle the app's HTML + CSS + JS + a seeded snapshot of sample/mock list JSON + a `LocalStorageIntranetClient` implementation of the exact same `window.IntranetApp` SDK interface into a **single self-contained `.html` file** (plus optional `.zip` with `README.md` & `app-reference.md`).
   - Opening the exported `.html` directly via `file://` in any browser MUST work offline with `localStorage` CRUD persistence under a scoped key (`intranet_mockup_<appId>`), requiring zero server auth, zero Node.js, and zero network calls.

---

## Verification Gate (Must Pass Before Activity 12)

- [ ] Mock/test calls across all 8 provider adapters pass; Vault credentials never appear in HTTP responses, chat logs, or error logs.
- [ ] Exhausting a user's daily AI token quota blocks the next prompt with `429` (`QUOTA_EXCEEDED`).
- [ ] AI chatbot attempting to create a list in a site where the user only has `Read` permission fails cleanly with `403`.
- [ ] Custom app rendered inside `<iframe sandbox="allow-scripts">` attempting `window.parent.document.cookie` throws `SecurityError` while `window.IntranetApp.lists.getItems(...)` succeeds via `postMessage` bridge.
- [ ] Exported AI mockup `.html` opens offline without a web server and persists added/edited mock items in `localStorage` across page reloads.
