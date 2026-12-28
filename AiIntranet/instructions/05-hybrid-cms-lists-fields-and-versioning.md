# Activity 05: Hybrid CMS Dynamic Lists, Full Field Catalog & Draft/Publish Versioning

**Requirements Covered:** `LL-01`, `LL-03`, `LL-04`, `LL-05`, `LL-06`, `LL-09`, `LL-12`, `TC-02`, `td-6`, `td-14`  
**Prerequisites:** Activity 04 passing.

---

## Goal
Implement the dynamic list engine supporting **all 15+ CMS and headless field types**, dynamic schema migrations, **server-side `.NET` batched lookup resolution** across tables/content databases, **major/minor version history** with **Draft / In Review / Published / Scheduled / Archived** states, live-vs-draft pointer separation, and authorized **publish preview**.

---

## Task 1: Complete Field Type Catalog (`FieldType` Enum & Validators)

Implement `FieldDefinition` and `IFieldTypeHandler` for EVERY field type below in `Intranet.Domain` / `Intranet.Application`:

| Field Type | Storage Mapping | Validation & Output Behavior |
| :--- | :--- | :--- |
| `SingleLineText` | `VARCHAR/NVARCHAR(500)` | `MaxLength`, `MinLength`, `RegexPattern`, trimmed |
| `MultiLineText` | `TEXT/NVARCHAR(MAX)` | Plain text (HTML-encoded on output) |
| `RichText` | `TEXT/NVARCHAR(MAX)` | Supports input as sanitized HTML or Markdown; configurable output format (`html`, `markdown`, `ast`) |
| `Number` | `DECIMAL(18,4)` or `BIGINT` | Subtypes: `Integer`, `Decimal`, `Currency` (ISO code), `Percentage`; `Min`, `Max` |
| `Boolean` | `BOOLEAN` / `BIT` / `INTEGER` | Strict `true`/`false` |
| `Date` / `DateTime` | `DATETIME2` / `TIMESTAMPTZ` / ISO-8601 | UTC stored internally; timezone-aware ISO-8601 formatting |
| `Choice` / `MultiChoice` | String / JSON array | Validate every selected option against `AllowedChoices` enum list |
| `Lookup` / `MultiLookup` | `GUID`/`BIGINT` or JSON array of IDs | References `TargetSiteId`, `TargetListId`, `DisplayField`, optional `ExtraFields[]` |
| `PeoplePicker` / `GroupPicker` | User/Group ID or JSON array | Validates active user/group IDs; hydrates `{ id, displayName, email? }` |
| `Hyperlink` | JSON `{ url, label, openInNewTab }` | Rejects `javascript:` / `data:` URIs; allows `https://`, `http://`, relative `/` |
| `Slug` | `VARCHAR(200)` (indexed unique option) | Auto-slugify if blank (`^[a-z0-9]+(?:-[a-z0-9]+)*$`); enforce uniqueness per list |
| `Taxonomy` | JSON array of term IDs/tags | Links to site/global `TaxonomyTerm` hierarchy or folksonomy tags |
| `MediaReference` | JSON `{ libraryId, itemId, alt, focalPoint? }` | Validates target library item exists & caller has permission |
| `JsonBlock` | `JSONB` / `NVARCHAR(MAX)` / `JSON` | Validates against optional JSON Schema (supports repeatable component blocks for headless CMS) |
| `Computed` | Virtual / cached column | Evaluated deterministically server-side from row fields (read-only on API writes; safe expression evaluator, NEVER `eval`/C# scripting) |

* All columns support: `IsRequired`, `DefaultValue`, `IsUnique`, `IsIndexed`, `ValidationRulesJson`, `LocalizedLabelsJson`, and `DisplayOrder`.
* **Safe DDL Execution:** Whenever a list or column is created/altered, run `IDynamicListMigrationService` validating identifiers via `SqlIdentifierValidator` and registering columns in `ListFieldDefinitions`.

---

## Task 2: Server-Side .NET Lookup Resolution (No Cross-DB SQL Joins Required)

Implement `IServerSideLookupResolver` in `Intranet.Application`:

1. **Query Primary Page First:** Execute paged Dapper query against the source list table (resolving sort/filter/page on local indexed columns).
2. **Batch Collect Lookup IDs:** Scan the returned rows for all `Lookup`, `MultiLookup`, `PeoplePicker`, and `MediaReference` columns. Group distinct IDs by `(TargetContentDatabaseId, TargetSiteId, TargetListId)`.
3. **Cross-Site Check:** If `TargetSiteId != SourceSiteId`, verify `ICrossSiteGovernanceService` allows read access; if denied, omit/mask restricted lookup values cleanly rather than failing the whole row or leaking data.
4. **Batched `IN (...)` Fetch:** Execute **one parameterized Dapper query per target list** (`WHERE Id IN @Ids AND PublishedVersionId IS NOT NULL`) respecting target-item ACLs (`IPermissionEvaluator.FilterReadableIdsAsync`).
5. **Hydrate & Return:** Attach resolved `{ id, title, fields }` objects to DTOs in memory.
6. **Cross-DB Filtering/Sorting Strategy:** When a caller filters on a lookup display field across separate tables/databases, execute a bounded pre-query on the target list (`SELECT Id FROM ... WHERE DisplayField LIKE @Search LIMIT 500`) and pass matching IDs into the source query `WHERE LookupCol IN @MatchedIds`.

---

## Task 3: Major/Minor Version History + Draft, Review, Publish & Preview (`LL-03`, `LL-12`)

Implement a unified versioning model for **every list item** (and share the contract with libraries in Activity 06):

### Data Model (`ListItem` + `ListItemVersions`)
* **`ListItem` header row:**
  * `Id`, `ListId`, `CurrentPublishedVersionId` (nullable), `LatestVersionId`, `PublishStatus` (`Draft | InReview | Published | Scheduled | Archived`), `ScheduledPublishUtc`, `RowVersion` (optimistic concurrency), `CreatedBy`, `CreatedUtc`, `UpdatedUtc`.
* **`ListItemVersions` table (immutable snapshots):**
  * `Id`, `ListItemId`, `MajorVersion` (`int`), `MinorVersion` (`int`, e.g., `1.0` published, `1.1` draft), `Status` (`Draft | InReview | Published | Scheduled | Archived`), `FieldValuesJson` (or typed snapshot), `LocaleValuesJson`, `AuthorId`, `ReviewerId?`, `ChangeNote`, `CreatedUtc`, `PublishedUtc?`.

### Lifecycle Rules (Enforce Strictly in Domain/Application)
1. **Create Draft:** Creates `v0.1` (`Status = Draft`), `CurrentPublishedVersionId = null`. Invisible to `Read` users.
2. **Edit Published Item:** Creates a new minor draft version (e.g., `v1.0` stays `CurrentPublishedVersionId`; `v1.1` becomes `LatestVersionId` with `Status = Draft`). **Standard readers still see `v1.0` untouched.**
3. **Submit for Review (`InReview`) & Approve/Publish (`Published`):** Moves draft to next major version (`v2.0`), sets `CurrentPublishedVersionId = v2.0`, clears old scheduled state, and writes a `content.published` event to `OutboxMessages` in the same DB transaction.
4. **Scheduled Publish (`Scheduled`):** Stores `ScheduledPublishUtc`; background cron job in Activity 09 transitions it to `Published` at due time and emits `content.published`.
5. **Preview Mode (`?preview=true` or scoped Preview Token):**
   - If caller has `ViewDraftPreview` (author/editor/reviewer) OR presents a valid time-bounded HMAC-signed `PreviewToken` bound to `(SiteId, ListId, ItemId, VersionId)`, return `LatestVersionId` (the draft).
   - Otherwise return **`403 Forbidden`** (never silently downgrade or leak draft fields).
6. **Compare (Diff) & Restore:**
   - `CompareVersionsAsync(itemId, vA, vB)` returns field-by-field diff JSON.
   - `RestoreVersionAsync(itemId, targetVersionId)` creates a new draft (or published) copy from `targetVersionId` rather than mutating old snapshots.

---

## Task 4: Views & Validation Rules

Support configurable `ListView` definitions (`FilterJson`, `SortJson`, `VisibleFields[]`, `ViewType`: `Table | Cards | Calendar | Board | Gallery`, `PageSize`) and server-side validation rules (`RequiredIf`, cross-field comparisons, regex, unique constraints).

---

## Verification Gate (Must Pass Before Activity 06)

- [ ] Unit tests validate every single one of the **15+ field types** (valid inputs, invalid inputs, `javascript:` URL rejection, invalid slug rejection, computed formula evaluation).
- [ ] Integration test proves **server-side batched `.NET` lookup hydration** resolves lookups across two separate lists/content DBs without SQL `JOIN`s and enforces target-list permissions (no N+1 query blowup).
- [ ] Draft/Publish/Preview isolation test: editing a `v1.0` published item creates `v1.1` draft; `Read` user still receives `v1.0` (and gets `403` on `?preview=true`), while `Member`/`Owner`/preview-token receives `v1.1`; publishing promotes to `v2.0` and queues a `content.published` outbox row.
