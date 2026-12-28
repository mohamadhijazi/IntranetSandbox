# Activity 10: SMTP, Inbound Email-to-List, Content Webhooks & Outbound Connectors

**Requirements Covered:** `SMTP-01`–`SMTP-16`, `CN-02`–`CN-04`, `TC-04`, `TC-06`, `TC-08`, `TR-06`, `td-8`  
**Prerequisites:** Activity 09 passing.

---

## Goal
Implement outbound SMTP with durable queuing and rate limits, secure inbound email parsing and routing into lists/libraries (with malware checks, quarantine, and reply threading), **Content Webhooks** (`content.*`, `media.*`, `schema.*`), and **outbound-only REST/OData/GraphQL generic connectors** with SSRF defenses.

---

## Task 1: Outbound SMTP & Durable Mail Queue (`SMTP-01`–`SMTP-05`)

1. Configure `SmtpSettings` (server, port, TLS/StartTLS/SSL, sender address, relay rules; password stored strictly in `ISecretProvider` / Vault). Wire a `mailpit` container (`profiles: ["mailpit"]`) in `docker/docker-compose.dev.yml` on `private_backend` for local SMTP/IMAP end-to-end testing.
2. **Email Templates (`SMTP-03`):**
   - Multilingual branded HTML + plain-text templates using Razor-free safe token substitution (`{{SiteTitle}}`, `{{ItemUrl}}`), HTML-encoded values, strict header-injection prevention (strip `\r`/`\n` from subject/recipient headers), and recipient allow/deny policy enforcement.
3. **Durable `MailQueue` (`SMTP-04`, `SMTP-05`):**
   - States: `Queued`, `Sending`, `Sent`, `Retrying`, `Bounced`, `DeadLetter`, `Cancelled`.
   - Exponential backoff retries; admin UI/API to inspect queue, cancel, or retry dead-letter messages.
   - Configurable outgoing rate limits per `User`, `Site`, `App`, `Connector`, and `ServiceAccount`.
   - Never log raw credentials, access tokens, or full external SMTP error internals to ordinary logs or browser users (`SMTP-11`).

---

## Task 2: Inbound Email Parsing & List/Library Routing (`SMTP-06`–`SMTP-16`)

1. **Inbound Ingestion (`SMTP-06`):** Implement via `IInboundEmailReceiver` supporting:
   - IMAP polling adapter (`MailKit.Net.Imap`) reading envelope/header routing (`Delivered-To`, `X-Original-To`, `To`) AND/OR an authenticated inbound mail-gateway HTTP webhook (`/api/v1/webhooks/inbound-email`).
2. **MIME Parsing & Security (`SMTP-07`, `SMTP-09`, `SMTP-10`, `SMTP-14`):**
   - Parse with `MimeKit`: sender, recipients, subject, plain-text body, HTML body, `Message-ID`, `In-Reply-To`, `References`, headers, embedded CID images, and attachments.
   - **Sanitize HTML** server-side (`HtmlSanitizer` / `AngleSharp`): strip `<script>`, event handlers, `javascript:`, and unsafe external resource URLs (`img src="http://..."` policy-controlled; rewrite approved CID images to library attachment URLs).
   - Run every attachment through Activity 06's upload pipeline (extension blacklist, MIME check, size limits, `IMalwareScanner`).
   - **Duplicate Detection (`SMTP-10`):** Deduplicate via `(TargetRouteId, NormalizedMessageId)` unique constraint.
3. **Email-Enabled List/Library Routing (`SMTP-08`, `SMTP-12`–`SMTP-16`):**
   - Site owners/admins assign one or more inbound addresses (e.g., `tickets+hr@intranet.company`) to a list or library, with allowlists, domain filters, optional SPF/DKIM header verification, and **Quarantine / PendingApproval** queue for unknown senders (`SMTP-15`).
   - Configurable field mapping: `From`, `To/Cc`, `Subject`, `SentUtc`, `ReceivedUtc`, `TextBody`, `SanitizedHtmlBody`, `HeadersJson`, `Attachments` (stored in target or associated library).
   - **Reply Threading (`SMTP-16`):** Match `In-Reply-To` / `References` / subject correlation tag against existing list items to append/update replies only when routing policy permits.

---

## Task 3: Content Webhooks (`CN-02`–`CN-04`)

Implement `ContentWebhookDispatcher` reading `OutboxMessages`:
1. **Supported Events:** `content.draft.created`, `content.draft.updated`, `content.published`, `content.unpublished`, `content.archived`, `content.deleted`, `media.updated`, `schema.updated`.
2. **Subscription Rules (`ContentWebhookSubscription`):** Scoped to `SiteId`, optional `ListId` or `LibraryId`, `EventFilter[]`, `TargetUrl` (HTTPS required + SSRF validated), `PayloadMode` (`ReferenceOnly` vs `AuthorizedSnapshot`), secret in `ISecretProvider`.
3. **Delivery Guarantees:**
   - Sign payload using HMAC-SHA256 header `X-Intranet-Signature: t=<unix>,v1=<hex>`, plus `X-Intranet-Event`, `X-Idempotency-Key`, and `X-Correlation-Id`.
   - Enforce bounded timeouts, exponential backoff retries, and dead-letter queue (`ContentWebhookDeliveries`) with admin retry.

---

## Task 4: Outbound Generic Connectors (`CN-02`–`CN-03`, `TR-06`)

Implement `IOutboundConnectorClient` for **external applications outside the platform**:
1. **Supported Protocols (Client-Only):**
   - `REST` (JSON endpoint + query/header/OAuth2/API-key auth + JSONPath mapping)
   - `OData` (`$select`, `$filter`, `$top`, automatic `@odata.nextLink` pagination)
   - `GraphQL` (`POST` parameterized GraphQL query + variables + JSON path extraction — NO server hosting)
2. **SSRF Protection (`SsrfGuardDelegatingHandler`):**
   - Before every outbound HTTP call (connectors & webhooks), resolve target DNS and reject loopback (`127.0.0.0/8`, `::1`), RFC1918 private networks (`10/8`, `172.16/12`, `192.168/16`), link-local/cloud metadata (`169.254.0.0/16`), and non-HTTPS schemes unless explicitly allowlisted by a Global Admin.

---

## Verification Gate (Must Pass Before Activity 11)

- [ ] Outbound SMTP test (verified against Docker `mailpit` or local test sink) queues email, masks credentials in logs, handles retries, and moves permanently failing mail to `DeadLetter`.
- [ ] Inbound MIME email with safe attachment + `<script>` tag creates a list item with sanitized HTML and stores attachment in `FileChunks`; duplicate `Message-ID` is ignored; blocked `.exe` attachment or unknown sender goes to quarantine.
- [ ] Publishing a list item fires `content.published` webhook with valid HMAC-SHA256 signature verifiable by receiver; SSRF test blocks `http://169.254.169.254/latest/meta-data/` and `http://127.0.0.1:5432/`.
- [ ] Outbound GraphQL and OData client tests parse paginated external mock responses into mapped target list items while respecting site permissions.
