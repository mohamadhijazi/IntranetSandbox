# Building AI Intranet JS/HTML/CSS Apps

This guide is for a vibe-coding agent or developer generating plain JavaScript, HTML, and CSS apps for AI Intranet. Use the REST API for provisioning sites, subsites, lists, libraries, groups, permissions, and content.

## 1. Use the correct app type

AI Intranet supports two delivery modes:

1. **Hosted custom app**
   - Create HTML with the custom-app API.
   - Publish the app.
   - It runs inside an opaque sandboxed iframe.
   - Call `window.IntranetApp.catalog()` first. It returns the resolved `site` context for the workspace that hosts the app, plus visible `lists` and `libraries`.
   - The live sandbox bridge supports reads and viewer-approved scheduled jobs.
     - `IntranetApp.lists.getItems(key)`
     - `IntranetApp.libraries.getItems(key)`
     - `IntranetApp.jobs` in a [published app](#scheduled-jobs)

2. **Standalone HTML/JS app**
   - For direct `fetch`, open the HTML file from a [trusted document library](README.md#document-library-html) with `LibraryHtml__TrustedSameOrigin=true`. Use relative paths for linked scripts and stylesheets.
   - Serve the app from the same origin or call the intranet API through an approved integration.
   - Use the REST API directly.
   - Implement CSRF, authentication, and permissions correctly.
   - Resolve the current site/subsite from the browser path or navigation API before choosing IDs.

Do not assume sandboxed app JavaScript can call REST APIs directly. The custom-app CSP currently uses `connect-src 'none'`.

## Mandatory workspace resolution

HTML and JavaScript must resolve the workspace before it creates links, reads collections, or makes mutations. Never generate literal site IDs, subsite IDs, or collection keys unless the user supplied or selected them.

### Hosted custom app

Use the bridge as the source of truth:

```js
const catalog = await window.IntranetApp.catalog();
const context = catalog.site;

// context: { id, slug, title, subsiteId, subsiteSlug, path, apiUrl }
if (!context?.id) {
  throw new Error("This app is not running inside a resolvable intranet workspace.");
}

// Resolve collections by catalog slugs or IDs, never by a guessed key.
const projects = catalog.lists.find(item => item.slug === "projects");
const documents = catalog.libraries.find(item => item.slug === "documents");
```

The bridge is workspace-bound. Hosted app code must use `window.IntranetApp` methods and must not try to read `parent.location`, call `fetch`, `XMLHttpRequest`, WebSockets, or reconstruct a site GUID from URLs. The hosted app can resolve list and library IDs through `catalog()` and may use only the corresponding bridge methods.

### Standalone HTML/JS app

Standalone apps may call the REST API only when they are served on the same origin or use an approved server/integration. Resolve the browser location first, then fetch the exact site/subsite tree:

```js
async function resolveHostedContext() {
  if (window.IntranetApp) {
    const catalog = await window.IntranetApp.catalog();
    if (!catalog?.site?.id) throw new Error("Workspace context is unavailable.");
    return { kind: "hosted", ...catalog };
  }

  const parts = location.pathname.split("/").filter(Boolean);
  const siteIndex = parts.indexOf("sites");
  if (siteIndex < 0 || !parts[siteIndex + 1]) {
    throw new Error("Open this app inside an intranet site.");
  }

  const siteSlug = decodeURIComponent(parts[siteIndex + 1]);
  let apiUrl = `/api/v1/sites/by-slug/${encodeURIComponent(siteSlug)}`;
  for (let i = siteIndex + 2; i + 1 < parts.length; i += 2) {
    if (parts[i] !== "subsites") break;
    apiUrl += `/subsites/${encodeURIComponent(decodeURIComponent(parts[i + 1]))}`;
  }

  const response = await fetch(`${apiUrl}/tree?preview=true`, {
    credentials: "same-origin",
    headers: { "Accept": "application/json" }
  });
  if (!response.ok) throw new Error(`Unable to resolve hosted site: ${response.status}`);
  const context = await response.json();
  return { kind: "standalone", site: context, lists: context.lists, libraries: context.libraries };
}
```

Use the resolved `siteId`, `subsiteId`, `apiUrl`, list IDs, and library IDs for subsequent operations. If resolution fails, stop and show an error rather than falling back to another site.

### Available feature surfaces

| Surface | Hosted bridge | Same-origin REST / PAT REST |
| --- | --- | --- |
| Resolve workspace and visible collections | `catalog()` | `/api/v1/me/navigation`, `/api/v1/sites/{siteId}/tree`, and `by-slug` routes |
| Read list items | `IntranetApp.lists.getItems(key, options)` | List item GET endpoints |
| Create/update/publish/delete list items | `createItem`, `updateItem`, `publishItem`, `deleteItem` | List item POST/PUT/PUBLISH/DELETE endpoints |
| Read/upload library files | `IntranetApp.libraries.getItems(key, options)`, `upload(key,file,fields)` | Library item GET/POST/PUT endpoints |
| List, create and invoke connectors | `IntranetApp.connectors.list()` and `invoke(...)` | `/api/v1/sites/{siteId}/connectors` and operation invoke endpoints |
| Scheduled jobs | `IntranetApp.jobs.*` in published apps | Site/subsite `/jobs` and `/apps/{appId}/jobs` endpoints |
| Provision sites, subsites, lists and libraries | Not available in the sandbox | REST `POST` endpoints in this guide |
| Groups and permissions | Read access is enforced by the bridge | REST permission and membership endpoints |

The hosted bridge is intentionally narrower than REST. Do not add direct network code to a hosted app: use the bridge, and route provisioning or privileged writes through server-side code or an approved integration.

## 2. Authentication

For a browser app running on the same origin, use the signed-in cookie session.

Every state-changing request needs:

- `X-CSRF-Token`
- `X-Correlation-Id`
- `Content-Type: application/json` for JSON requests

Get the CSRF token:

```http
GET /api/v1/auth/csrf
Accept: application/json
```

Example:

```js
const correlationId = crypto.randomUUID();

const csrfResponse = await fetch("/api/v1/auth/csrf", {
  credentials: "same-origin",
  headers: {
    "Accept": "application/json",
    "X-Correlation-Id": correlationId
  }
});

const { requestToken } = await csrfResponse.json();
```

For REST tools or external integrations, create a scoped Personal Access Token and send:

```http
Authorization: Bearer PREFIX.SECRET
```

Do not put a PAT in generated browser JavaScript or HTML. Use server-side code or an approved secret store for PAT authentication.

## 3. Discover the site and subsite

Get navigation:

```http
GET /api/v1/me/navigation
Authorization or same-origin cookie
```

Get a site tree:

```http
GET /api/v1/sites/{siteId}/tree?preview=true
```

The result contains:

- `siteId`
- `subsiteId`
- `lists`
- `libraries`
- `subsites`
- `pages`
- `apps`
- `permissions`

For nested subsites, use the slash-based scoped URL:

```text
/api/v1/sites/{siteId}/subsites/{subsiteSlug}
```

Add nested subsites by repeating:

```text
/api/v1/sites/{siteId}/subsites/{sub1}/subsites/{sub2}
```

## 4. Create a subsite

```http
POST /api/v1/sites/{siteId}/subsites
Content-Type: application/json
X-CSRF-Token: ...
```

Body:

```json
{
  "slug": "project-team",
  "title": "Project Team",
  "inheritPermissions": true
}
```

For an existing nested subsite, use:

```text
POST /api/v1/sites/{siteId}/subsites/{parentSlug}/subsites
```

Requirements:

- Use lowercase DNS-style slugs.
- The caller needs `ManageSite`.
- If `inheritPermissions=false`, the caller also needs `ManagePermissions`.

## 5. Create a list

```http
POST /api/v1/sites/{siteId}/lists
Content-Type: application/json
X-CSRF-Token: ...
```

Nested subsite URL:

```text
POST /api/v1/sites/{siteId}/subsites/{subsiteSlug}/lists
```

Example:

```json
{
  "name": "Projects",
  "slug": "projects",
  "fields": [
    {
      "internalName": "Title",
      "label": "Project title",
      "type": "SingleLineText",
      "isRequired": true,
      "isIndexed": true,
      "maxLength": 256
    },
    {
      "internalName": "Status",
      "label": "Status",
      "type": "Choice",
      "allowedChoicesJson": "[\"Draft\",\"Active\",\"Closed\"]",
      "isRequired": true
    },
    {
      "internalName": "DueDate",
      "label": "Due date",
      "type": "Date"
    }
  ]
}
```

Supported field types include:

- `SingleLineText`
- `MultiLineText`
- `RichText`
- `Number`
- `Boolean`
- `Choice`
- `MultiChoice`
- `Date`
- `DateTime`
- `Slug`
- `Lookup`
- `MultiLookup`
- `PeoplePicker`
- `GroupPicker`
- `Taxonomy`
- `Hyperlink`
- `MediaReference`
- `JsonBlock`
- `Computed`

Get available field, number, and rich-text format names:

```http
GET /api/v1/sites/{siteId}/columns
```

Column keys must be identifiers matching:

```text
[A-Za-z_][A-Za-z0-9_]*
```

Reserved keys include `Id`, `_version`, `_status`, and `_path`.

## 6. Create a library

```http
POST /api/v1/sites/{siteId}/libraries
Content-Type: application/json
X-CSRF-Token: ...
```

Nested subsite URL:

```text
POST /api/v1/sites/{siteId}/subsites/{subsiteSlug}/libraries
```

Example:

```json
{
  "name": "Shared Documents",
  "slug": "shared-documents",
  "fields": [
    {
      "internalName": "Department",
      "label": "Department",
      "type": "Choice",
      "allowedChoicesJson": "[\"HR\",\"IT\",\"Finance\"]"
    }
  ]
}
```

## 7. Get list and library schemas

List:

```http
GET /api/v1/sites/{siteId}/lists/{listId}
```

Library:

```http
GET /api/v1/sites/{siteId}/libraries/{libraryId}
```

The response includes:

- `id`
- `name`
- `slug`
- `fields`
- `permissions`

## 8. Manage list items

Create a draft:

```http
POST /api/v1/lists/{listId}/items
Content-Type: application/json
X-CSRF-Token: ...
```

Body:

```json
{
  "fieldValues": {
    "Title": "Website redesign",
    "Status": "Active",
    "DueDate": "2027-01-31"
  },
  "localeValuesJson": "{}",
  "changeNote": "Created from the app"
}
```

Get published items:

```http
GET /api/v1/lists/{listId}/items?take=50&skip=0&preview=false
```

Get one item:

```http
GET /api/v1/lists/{listId}/items/{itemId}?preview=false
```

Update a draft:

```http
PUT /api/v1/lists/{listId}/items/{itemId}
If-Match: "rv-ROW-VERSION-LATEST-VERSION-ID"
Content-Type: application/json
X-CSRF-Token: ...
```

Submit for review:

```http
POST /api/v1/lists/{listId}/items/{itemId}/review
```

Publish:

```http
POST /api/v1/lists/{listId}/items/{itemId}/publish
```

Schedule publication:

```http
POST /api/v1/lists/{listId}/items/{itemId}/schedule
Content-Type: application/json
```

```json
{
  "publishAtUtc": "2027-01-31T10:00:00Z"
}
```

Restore a version:

```http
POST /api/v1/lists/{listId}/items/{itemId}/versions/{versionId}/restore
```

Compare versions:

```http
GET /api/v1/lists/{listId}/items/{itemId}/versions/compare?firstVersionId={id}&secondVersionId={id}
```

## 9. Manage library folders

List folders:

```http
GET /api/v1/libraries/{libraryId}/folders
```

Create a folder:

```http
POST /api/v1/libraries/{libraryId}/folders
Content-Type: application/json
X-CSRF-Token: ...
```

```json
{
  "path": "contracts/2027"
}
```

Create parent folders first. A nested folder cannot be created unless its parent folder exists.

Delete an empty folder:

```http
DELETE /api/v1/libraries/{libraryId}/folders?path=contracts/2027
X-CSRF-Token: ...
```

## 10. Upload and download library files

Upload a file:

```http
POST /api/v1/libraries/{libraryId}/items
Content-Type: application/octet-stream
X-File-Name: report.pdf
X-Folder-Path: contracts/2027
X-File-Metadata: {"Department":"Finance"}
X-CSRF-Token: ...
```

Browser JavaScript example:

```js
async function uploadLibraryFile(libraryId, file, folderPath, metadata) {
  const csrf = await getCsrfToken();

  const response = await fetch(`/api/v1/libraries/${libraryId}/items`, {
    method: "POST",
    credentials: "same-origin",
    headers: {
      "Accept": "application/json",
      "Content-Type": "application/octet-stream",
      "X-CSRF-Token": csrf,
      "X-Correlation-Id": crypto.randomUUID(),
      "X-File-Name": encodeURIComponent(file.name),
      "X-Folder-Path": encodeURIComponent(folderPath),
      "X-File-Metadata": encodeURIComponent(JSON.stringify(metadata))
    },
    body: file
  });

  if (!response.ok) {
    throw new Error(await response.text());
  }
  return response.json();
}
```

Replace a file:

```http
PUT /api/v1/libraries/{libraryId}/items/{itemId}
Content-Type: application/octet-stream
X-File-Name: report.pdf
X-Folder-Path: contracts/2027
X-File-Metadata: {"Department":"Finance"}
X-CSRF-Token: ...
```

List library files:

```http
GET /api/v1/libraries/{libraryId}/items?preview=false&take=100&skip=0
```

Download a file:

```http
GET /api/v1/libraries/{libraryId}/items/{itemId}/download
```

Stream a file:

```http
GET /api/v1/libraries/{libraryId}/items/{itemId}/stream
Range: bytes=0-4194303
```

Publish a library file:

```http
POST /api/v1/libraries/{libraryId}/items/{itemId}/publish
X-CSRF-Token: ...
```

Delete/archive a library item:

```http
DELETE /api/v1/libraries/{libraryId}/items/{itemId}
X-CSRF-Token: ...
```

## 11. Manage people and groups

List active people:

```http
GET /api/v1/sites/{siteId}/people
```

List site groups:

```http
GET /api/v1/sites/{siteId}/groups
```

Create a custom group:

```http
POST /api/v1/sites/{siteId}/groups
Content-Type: application/json
X-CSRF-Token: ...
```

```json
{
  "name": "Project Editors",
  "type": "NamedRole"
}
```

Add a user to a group:

```http
PUT /api/v1/sites/{siteId}/groups/{groupId}/members/{userId}
X-CSRF-Token: ...
```

Remove a user:

```http
DELETE /api/v1/sites/{siteId}/groups/{groupId}/members/{userId}
X-CSRF-Token: ...
```

Read permissions:

```http
GET /api/v1/sites/{siteId}/libraries/{libraryId}/permissions
```

Set unique or inherited permissions:

```http
PUT /api/v1/sites/{siteId}/libraries/{libraryId}/permissions
Content-Type: application/json
X-CSRF-Token: ...
```

```json
{
  "inherit": false,
  "entries": [
    {
      "principalId": "GROUP-GUID",
      "principalType": "Group",
      "mask": 511
    }
  ]
}
```

Use the permission endpoint to discover valid permission names and masks. Never hard-code a mask without checking the active account's permissions.

The same permission endpoint shape is used for:

- Site
- Subsite
- List
- Library
- Page
- List item
- Library item

## 12. Create a custom app

Create a sandboxed app:

```http
POST /api/v1/sites/{siteId}/apps
Content-Type: application/json
X-CSRF-Token: ...
```

```json
{
  "name": "Project Dashboard",
  "html": "<main><h1>Project Dashboard</h1></main>"
}
```

The app runs with no direct `fetch`/XHR or external connections. Use the narrow live bridge for supported reads:

```js
const { site, lists, libraries } = await window.IntranetApp.catalog();
if (!site?.id) throw new Error("Workspace context is unavailable.");

const libraries = await window.IntranetApp.libraries.getItems("shared-documents");
const projects = await window.IntranetApp.lists.getItems("projects");
```

For direct writes, provisioning, permission changes or library uploads, use the REST API from one of these environments.

- Server-side code
- A browser app outside the custom-app sandbox
- A trusted integration with a scoped PAT

### Scheduled jobs

Use a button in a **published** app to request a recurring action. The portal asks the viewer to confirm each change. The server binds the app, site, subsite and signed-in creator. The app sees only that viewer's jobs for that app. The viewer can also manage them in the site's Scheduled jobs screen. Offline mockups do not run schedules.

```js
const jobs = window.IntranetApp.jobs;
document.querySelector("#remind").onclick = async () => {
  try {
    const job = await jobs.create({
      name: "Weekly review", action: "SendEmailNotification",
      cron: "0 9 * * MON", subject: "Review projects",
      body: "Check the project list and update your tasks."
    });
    document.querySelector("#status").textContent = "Next run " + job.nextRunUtc;
  } catch {
    document.querySelector("#status").textContent = "No reminder was scheduled.";
  }
};
const myJobs = await jobs.list();
if (myJobs.length) console.log(await jobs.history(myJobs[0].id));
```

Use `jobs.run(id)`, `pause(id)`, `resume(id)`, `cancel(id)`, `retry(id)` and `remove(id)` on the same bridge. Keep requests user-initiated. A rejected confirmation leaves the job unchanged.

For REST, append `/jobs` to the site or subsite API URL. The same endpoints under `/apps/{appId}/jobs` apply the published app and viewer filters. Use the usual CSRF header for browser writes or a user PAT with `Api:Write`. Schedules created with a PAT also check the token's current scope, expiry and revocation at execution. Site Create permission and target access are checked at creation and execution.

| Request relative to the jobs collection | Purpose |
| --- | --- |
| `GET /`, `GET /{id}` | List jobs or inspect one. Input is returned under `definition`. |
| `POST /` | Create a job using a flat definition like the object above. |
| `POST /{id}/run`, `/pause`, `/resume`, `/cancel`, `/retry` | Queue work or change state. Retry applies to the latest failed run. |
| `GET /{id}/history`, `GET /{id}/dead-letters` | Read up to 50 recent runs or the failures among them. |
| `DELETE /{id}` | Remove a schedule and its history once no run is active. |

Supply `name`, `action` and exactly one timing field. Use five-field `cron` in UTC, `intervalMinutes` from 1 through 525600, or a future ISO timestamp in `runAtUtc`. The service supports four actions.

| Action | Additional fields |
| --- | --- |
| `SendEmailNotification` | `subject`, `body`. The default recipient is the viewer's account email. Global admins outside the app bridge can specify a `recipients` array. |
| `CreateListItem` | `listId` and `fields` keyed by internal column name, for example `{"Title":"Weekly review"}`. Creates a draft. |
| `UpdateListItem` | `listId`, `itemId` and `fields`. Saves a draft and preserves omitted fields. Requires Edit and draft access. |
| `RunApprovedAiPrompt` | `provider`, `model`, `prompt`. Starts in PendingApproval. Output in history is limited to 4,000 characters. |

Global admins create schedules through the target site. Use `/api/v1/admin/jobs` to inspect and manage all sites, with additional POST commands `/{id}/approve`, `/{id}/disable` and `/{id}/enable`. Inputs are fixed after creation. Replace a schedule to change its definition. Keep secrets out of job definitions and prompts.

## 13. JavaScript helper

Use this helper for same-origin browser applications:

```js
async function api(path, { method = "GET", body, headers = {} } = {}) {
  const requestHeaders = {
    "Accept": "application/json",
    "X-Correlation-Id": crypto.randomUUID(),
    ...headers
  };

  if (!["GET", "HEAD", "OPTIONS"].includes(method)) {
    const csrfResponse = await fetch("/api/v1/auth/csrf", {
      credentials: "same-origin"
    });
    const { requestToken } = await csrfResponse.json();
    requestHeaders["X-CSRF-Token"] = requestToken;
  }

  if (body !== undefined) {
    requestHeaders["Content-Type"] = "application/json";
  }

  const response = await fetch(path, {
    method,
    credentials: "same-origin",
    headers: requestHeaders,
    body: body === undefined ? undefined : JSON.stringify(body)
  });

  if (!response.ok) {
    throw new Error(await response.text());
  }

  if (response.status === 204) return null;
  const text = await response.text();
  return text ? JSON.parse(text) : null;
}
```

Example usage:

```js
const hosted = await resolveHostedContext();
const site = hosted.site;
const apiUrl = site.apiUrl;

const list = await api(`${apiUrl}/lists`, {
  method: "POST",
  body: {
    name: "Projects",
    slug: "projects",
    fields: [
      {
        internalName: "Title",
        type: "SingleLineText",
        isRequired: true,
        maxLength: 256
      }
    ]
  }
});
```

## 14. Error handling

Handle these status codes:

- `400`: invalid request or folder/path
- `401`: authentication required
- `403`: permission or PAT scope denied
- `404`: site, subsite, list, library, or item not found
- `409`: duplicate, stale ETag, folder collision, or legal hold
- `412`: ETag or destination collision
- `413`: file-size quota exceeded
- `422`: validation or quota exceeded

Quota errors use:

```json
{
  "code": "QUOTA_EXCEEDED"
}
```

The response also includes quota headers:

- `X-Quota-Limit`
- `X-Quota-Used`
- `X-Quota-Remaining`

Treat both `413` and `422` with `code: "QUOTA_EXCEEDED"` as quota failures. Read the current values before retrying or prompting the user to upload less data:

```js
async function handleApiError(response) {
  const text = await response.text();
  let data = null;
  try { data = JSON.parse(text); } catch {}

  if (response.status === 413 ||
      response.status === 422 && data?.code === "QUOTA_EXCEEDED") {
    throw new Error(
      `Quota exceeded. limit=${response.headers.get("X-Quota-Limit") || "unknown"} ` +
      `used=${response.headers.get("X-Quota-Used") || "unknown"} ` +
      `remaining=${response.headers.get("X-Quota-Remaining") || "0"}`
    );
  }
  throw new Error(text || `Request failed (${response.status})`);
}
```

## 15. WebDAV folder operation

Generated apps can also manage a library by WebDAV:

```text
https://localhost:7215/webdav/sites/{site}/subsites/{sub1}/subsites/{sub2}/libraries/{library}
```

Supported WebDAV methods:

- `PROPFIND`: list folders and files
- `GET`: download/open files
- `HEAD`: inspect file metadata
- `PUT`: upload/replace files
- `MKCOL`: create folders
- `MOVE`: rename/move files and folders
- `COPY`: copy files and folders
- `DELETE`: delete permitted files or empty folders
- `LOCK`/`UNLOCK`: file edit locks

Use a PAT with:

- `WebDAV:ReadWrite`
- The correct site restriction
- Account permissions for the target library

## 16. Security rules

Generated apps must:

- Never expose PATs or secrets.
- Use CSRF protection for state-changing requests.
- Use `encodeURIComponent` for URL segments and folder names.
- Validate folder names; control characters, trailing dots/spaces, and forbidden characters are rejected.
- Check permissions before rendering management controls.
- Use ETags for list-item updates.
- Preserve legal holds and retention behavior.
- Reuse existing list/library IDs instead of provisioning duplicates.
- Add correlation IDs to trace all operations.
- Never place credentials or API keys in HTML or JavaScript.

## 17. Quick end-to-end example

1. Authenticate in the browser.
2. Fetch `/api/v1/me/navigation`.
3. Select or create a site/subsite.
4. Create a list and library.
5. Read the generated schema.
6. Create list draft items.
7. Create library folders.
8. Upload files with metadata.
9. Publish list/library content where approval is required.
10. Assign groups and permissions.
