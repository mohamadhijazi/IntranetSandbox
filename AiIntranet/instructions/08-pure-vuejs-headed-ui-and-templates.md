# Activity 08: Pure Vue.js Headed Portal & All 10 Site Templates (Zero Node.js / npm)

**Requirements Covered:** `PF-02`, `PF-05`, `PF-06`, `LL-11`–`LL-13`, `ST-09`, `TC-01`, `NFR-01`  
**Prerequisites:** Activity 07 passing.

---

## Goal
Build the browser-first, mobile-first headed intranet portal in **pure Vue.js 3 without Node.js, npm, or build tools**, referencing downloaded version-pinned JS/CSS libraries under `src/Intranet.Web/wwwroot/vendor/`, including list/library studios, media player, admin UI, and all 10 business site templates.

---

## Task 1: Zero-Node Frontend Vendor Setup (`wwwroot/vendor/` + Import Map)

1. Create `src/Intranet.Web/wwwroot/`:
   ```text
   wwwroot/
     index.html
     vendor/
       manifest.json          (exact version, source URL, SHA-256 hash per library)
       vue/
         vue.esm-browser.prod.js
       vue-router/
         vue-router.esm-browser.prod.js
       dompurify/
         purify.es.mjs
       styles/
         tokens.css
         layout.css
         components.css
     app/
       main.js
       api.js                 (fetch wrapper injecting X-Correlation-Id, CSRF, ETag, locale)
       i18n.js
       state.js               (Vue reactive() store — NO Pinia npm build needed)
       components/
         ...
       views/
         ...
   ```
2. Add a `<script type="importmap">` in `index.html`:
   ```html
   <script type="importmap">
   {
     "imports": {
       "vue": "/vendor/vue/vue.esm-browser.prod.js",
       "vue-router": "/vendor/vue-router/vue-router.esm-browser.prod.js",
       "dompurify": "/vendor/dompurify/purify.es.mjs"
     }
   }
   </script>
   <script type="module" src="/app/main.js"></script>
   ```
3. **CSP & Template Compilation Rule:**
   - Recommended: Write components using Vue `h()` render functions (or `vue.runtime.esm-browser.prod.js` + tiny template helper) so strict CSP (`script-src 'self'`) never needs `'unsafe-eval'`. If inline string `template:` is used on the main portal with `vue.esm-browser.prod.js`, document `'unsafe-eval'` strictly scoped away from sandboxed AI app iframes (`AI-04`/`AI-07`).
4. **NEVER** add `package.json`, `node_modules`, or `.vue` SFC compilation. Always sanitize rendered rich text/HTML via `DOMPurify.sanitize(...)`.

---

## Task 2: Mobile-First Responsive Layout & Accessibility (`PF-05`, `NFR-01`)

1. CSS requirements in `wwwroot/vendor/styles/`:
   - CSS Grid / Flexbox fluid layouts (`minmax(0, 1fr)`), CSS custom properties, `@media` breakpoints for mobile (`<640px`), tablet (`640px–1024px`), desktop (`>1024px`), portrait and landscape.
   - **200% browser zoom safety:** Use `rem`/`em` typography, no fixed-pixel heights/widths on primary workflows, horizontal-scroll table wrappers OR responsive stacked card view on narrow viewports.
   - Keyboard navigation (`tabindex`, `:focus-visible`, ARIA landmarks/dialogs) and touch-friendly tap targets (`>= 44x44px`).
   - Support dynamic `dir="rtl"` / `dir="ltr"` switching driven by active locale (`PF-06`).

---

## Task 3: Core Headed Portal Modules (`wwwroot/app/`)

Build clean, modular vanilla JS ES modules consuming `/api/v1/...` so business users can navigate, browse, filter, edit, share, and collaborate effortlessly:

1. **Intranet Home, Site Navigation & Discovery Shell (`PF-05`, `ST-01`, `ST-02`):**
   - Public `/about` & `/login` entry; authenticated **Intranet Hub Home** displaying My Sites, Pinned/Recent Sites & Libraries, Announcements, My Assigned Tasks, and Activity Feed.
   - Persistent top navbar + site switcher (`/sites/{slug}`) + **collapsible left Site Navigation Sidebar** populated from `/api/v1/me/navigation` & `/api/v1/sites/{siteId}/tree` (Subsites, Lists, Libraries, Pages, Templates, Custom Apps) + clickable breadcrumb trail.
   - **URL-synced deep linking:** `/sites/{siteSlug}/lists/{listSlug}?view=...&filter=...&sort=...&q=...&page=...` and `/sites/{siteSlug}/libraries/{libSlug}?path=/folder&ext=...` so bookmarking, sharing links, and browser Back/Forward always preserve state.
   - Global instant search bar with grouped results (Sites, List Items, Documents, Apps), SignalR notification toast center, profile/PAT token manager (`LL-07`), and language switcher (`i18n.js`).
2. **Interactive List Explorer, Filtering, Views, Forms & Studio (`LL-03`–`LL-06`, `LL-10`):**
   - **View Switcher & Saved Views:** switch seamlessly between `Table`, `Cards`, `Calendar`, `Kanban Board`, and `Gallery` views; save/share personal or site-wide views (`ListView`).
   - **Easy Data Filtering, Sorting & Grouping:** instant keyword box (`q`), quick filter pills (publish status, choice values, assigned user, date presets), visual multi-condition filter builder (`contains`, `equals`, `range`, `between`, `lookup`, `people`), clickable multi-column sort headers, collapsible `Group By` sections, column show/hide toggles, and pagination controls.
   - **Dynamic Field-Aware Forms & Bulk Toolbar:** auto-generated Create/Edit slide-over drawer rendering native/custom controls for all 15+ field types (PeoplePicker autocomplete, searchable Lookup selector, RichText HTML/Markdown toggle, Slug auto-preview, repeatable JsonBlock rows, MediaReference library picker) with real-time validation; inline quick-edit; bulk selection toolbar (`Publish`, `Archive`, `Delete`, `Update Field`, `Export CSV/JSON`).
   - **Draft / Review / Preview / Publish UX & Version History (`LL-03`):** clear status badges, one-click `Preview Draft` banner, `Schedule Publish` modal, and side-by-side **Version History / Diff / Restore** drawer.
   - **List Studio & Permissions Drawer (`AA-06`):** visual column/validation/view editor, quota bar (`LL-10`), and user-friendly **Share / Permissions** dialog (break/restore inheritance, search users/groups, assign `Read`/`Member`/`Owner`).
3. **Interactive Document & Media Library Explorer (`LL-02`, `LL-03`, `LL-07`, `LL-14`):**
   - **Breadcrumb Folder Browser** with Grid/List toggle, **Library Filter Bar** (search filename/metadata, filter by extension/file type, author, modified date range, tags, publish status), and multi-column sorting.
   - **Drag-and-Drop Multi-File Chunked Uploader** with live progress, quota warnings, and blacklist/AV error feedback.
   - **Row Actions & Context Menu:** `Preview` (images, PDF, sanitized text/Markdown, Video), `Download`, `Move To` / `Copy To` folder picker, `Rename`, `Delete`, `Versions / Draft / Publish`, `Permissions / Share`, `Copy Direct Link`, and **"Open in Explorer"** modal (showing the WebDAV URL + one-click PAT generator).
   - HTML5 `<video>` player with seek bar, volume, fullscreen, `<track>` captions/subtitles, and automatic fallback banner/button to **Lazy Download** when `streamMode === "LazyDownloadFallback"`.
4. **Embedded Site AI Workspace & Administration Console (`AD-01`–`AD-09`, `AI-01`–`AI-09`):**
   - Site-level AI Assistant drawer (with Plan-and-Confirm preview for actions, isolated `<iframe sandbox="allow-scripts">` live app runner, and one-click `Export Offline Mockup .html`).
   - Full Admin Console: users/groups/roles, permissions/broken inheritance matrix, Cross-Site Grants approval/revocation, Content DB registry, Vault & DB-account credential rotation schedule/manual rotate trigger (`SA-02`), Alternate Access Mappings, Retention/Legal Hold, Quotas, Backup/Restore, SMTP & Inbound Mail quarantine/dead-letter, Connectors & Content Webhooks, AI Provider/Quota/Skill approvals, Error Logs (with stack traces for admins), and Audit Log export.

---

## Task 4: All 10 Business Site Templates (`ST-09`, `LL-11`–`LL-13`)

Seed built-in approved template definitions (backed by lists, libraries, views, and pure Vue views):
1. **Wiki** — hierarchical pages, rich text/Markdown, backlinks, draft/preview/publish, version diff.
2. **Blog** — author posts, tags/taxonomy, rich text, comments, subscriptions, scheduled publishing.
3. **Team / News** — news feed, featured hero, publishing lifecycle, subscriptions.
4. **Announcements** — pinned notices, expiration dates, categories.
5. **Events** — event registration, date ranges, attendees, reminders, categories (`LL-12`).
6. **Calendars** — Month/Week/Day interactive calendar views, RRULE recurrence, overlays (`LL-12`).
7. **Discussion Boards** — nested threads, replies, emoji reactions, subscriptions, moderator queue (`LL-11`).
8. **Whiteboards (`LL-13`)** — browser `<canvas>` / SVG drawing + text notes synced in real time over **SignalR**, persisting vector JSON snapshots into DB-managed library/app storage under the target site's ACLs and retention rules.
9. **Tasks** — assignments (`PeoplePicker`), priorities, statuses, due dates, notifications (`LL-11`).
10. **Projects** — Kanban board + timeline/list view, task dependencies, percent-complete progress (`LL-11`).

*(Note: Ensure all 10 templates remain editable by business users via standard site/list/column/view/permission settings per `ST-09`.)*

---

## Verification Gate (Must Pass Before Activity 09)

- [ ] Repository contains **no** `package.json`, `node_modules`, or Node.js build steps; `wwwroot/vendor/manifest.json` SHA-256 hashes match local vendor files.
- [ ] All main portal pages render cleanly with zero console errors or CSP violations, and remain fully usable at `375px` mobile width and `200%` desktop browser zoom.
- [ ] End-to-end navigation works smoothly from Home -> Site -> Subsite -> List -> Library via sidebar & breadcrumbs, preserving URL query state across browser Back/Forward and reloads.
- [ ] List & Library filtering works cleanly in UI (keyword search, column filter pills, multi-field filter builder, sort, group-by, saved view switching, bulk publish/export CSV) across all 15+ field types, draft/preview/publish, and version restore.
- [ ] Video player plays streamable MP4 via HTTP `206` range requests and displays the lazy-download fallback for unsupported/oversized videos.
