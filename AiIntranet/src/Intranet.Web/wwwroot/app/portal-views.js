import { Integrations } from "./integrations.js";
import { Skills } from "./skills.js";
import { Connectors } from "./connectors.js";
import { Jobs } from "./jobs.js";
import { h, onMounted, ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { api, getCsrfToken, search } from "./api.js";
import { Accounts, Tokens } from "./accounts.js";
import { builtInTemplates } from "./template-catalog.js";
export const SearchView = {
  setup() {
    const route = useRoute(), router = useRouter(), query = ref(String(route.query.q ?? "")), results = ref([]), error = ref(""), loading = ref(false);
    async function run() { router.push({ path: "/search", query: { q: query.value } }); loading.value = true; try { const result = await search(query.value); results.value = result?.items ?? result ?? []; } catch (e) { error.value = e.message; } finally { loading.value = false; } }
    onMounted(() => { if (query.value) run(); });
    return () => h("section", [h("h1", "Search"), h("form", { class: "toolbar", onSubmit: event => { event.preventDefault(); run(); } }, [h("input", { type: "search", value: query.value, placeholder: "Search sites, lists, documents and apps", onInput: event => query.value = event.target.value }), h("button", { type: "submit", class: "button primary" }, "Search")]), error.value ? h("p", { class: "error", role: "alert" }, error.value) : null, loading.value ? h("p", { role: "status" }, "Searching…") : null, h("div", { class: "content-grid" }, results.value.map(item => h("article", { class: "card" }, [h("h2", item.title ?? item.name ?? "Result"), h("p", item.summary ?? item.text ?? "")]))) ]);
  }
};

export const TemplatesView = {
  setup() { const route = useRoute(); return () => {
    const selected = builtInTemplates.find(item => item.id === route.params.templateId);
    return h("section", [h("h1", selected?.name ?? "Site templates"), selected ? h("p", { class: "muted" }, selected.description) : null,
      selected ? h("p", { class: "card" }, "Template provisioning and editing are not connected to a site-creation API yet.") : null,
      h("div", { class: "content-grid" }, builtInTemplates.map(item => h("a", { class: "card card-link", href: `/templates/${item.id}`, key: item.id }, [h("h2", item.name), h("p", item.description)])))
    ]);
  }; }
};

export const ProfileView = Tokens;

export const AdminView = {
  setup() {
    const user = ref(null), usage = ref(null), queue = ref([]), errors = ref([]), error = ref(""), status = ref(""), accountId = ref("");
    const errorPage = ref(1), errorPageSize = ref(25), errorLoading = ref(false), errorCorr = ref(""), errorFrom = ref(""), errorTo = ref("");
    const departments = ref([]), deptLoading = ref(false), deptName = ref(""), deptSiteId = ref(""), deptEditing = ref(null);
    const dbConfigured = ref(false), dbConnectionString = ref(""), dbProvider = ref("Sqlite"), dbLoading = ref(false), dbManaged = ref(false);
    async function loadDatabaseConfig() {
      dbLoading.value = true;
      try {
        const config = await api("/api/v1/admin/database/configure");
        dbConfigured.value = config?.configured ?? false;
        dbManaged.value = config?.deploymentManaged ?? false;
        dbProvider.value = config?.provider ?? "Sqlite";
      } catch (e) { dbConfigured.value = false; } finally { dbLoading.value = false; }
    }
    async function saveDatabaseConfig(event) {
      event.preventDefault();
      dbLoading.value = true;
      try {
        const result = await api("/api/v1/admin/database/configure", { method: "POST", body: { connectionString: dbConnectionString.value, provider: dbProvider.value } });
        dbConfigured.value = result?.configured ?? false;
        dbConnectionString.value = "";
        await loadDatabaseConfig();
      } catch (e) { error.value = `Database config: ${e.message}`; } finally { dbLoading.value = false; }
    }
    async function loadErrors() {
      if (!(user.value?.roles ?? []).includes("GlobalAdmin")) return;
      errorLoading.value = true;
      try {
        const page = Math.max(1, Number(errorPage.value) || 1);
        const pageSize = Math.min(100, Math.max(1, Number(errorPageSize.value) || 25));
        const q = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
        if (errorCorr.value) q.set("correlationId", errorCorr.value);
        if (errorFrom.value) q.set("from", errorFrom.value);
        if (errorTo.value) q.set("to", errorTo.value);
        const data = await api(`/api/v1/admin/errors?${q}`);
        errors.value = data?.items ?? [];
      } catch (e) { error.value = `Error logs: ${e.message}`; } finally { errorLoading.value = false; }
    }
    async function loadDepartments() {
      deptLoading.value = true;
      try { departments.value = await api("/api/v1/admin/departments"); } catch (e) { error.value = `Departments: ${e.message}`; } finally { deptLoading.value = false; }
    }
    async function saveDepartment(event) {
      event.preventDefault();
      try {
        if (deptEditing.value) {
          await api(`/api/v1/admin/departments/${deptEditing.value.id}`, { method: "PUT", body: { name: deptName.value, siteId: deptSiteId.value || undefined } });
          deptEditing.value = null;
        } else {
          await api("/api/v1/admin/departments", { method: "POST", body: { name: deptName.value, siteId: deptSiteId.value || undefined } });
        }
        deptName.value = ""; deptSiteId.value = "";
        await loadDepartments();
      } catch (e) { error.value = `Department save: ${e.message}`; }
    }
    async function editDepartment(dept) {
      deptEditing.value = { id: dept.id };
      deptName.value = dept.name;
      deptSiteId.value = dept.siteId ?? "";
    }
    async function cancelEdit() { deptEditing.value = null; deptName.value = ""; deptSiteId.value = ""; }
    async function deleteDepartment(id) {
      if (!confirm("Delete this department?")) return;
      try { await api(`/api/v1/admin/departments/${id}`, { method: "DELETE" }); await loadDepartments(); } catch (e) { error.value = `Department delete: ${e.message}`; }
    }
    async function load() { try { user.value = await api("/api/v1/auth/me"); if (!(user.value.roles ?? []).includes("GlobalAdmin")) { error.value = "Global administrator access is required."; return; } await loadDatabaseConfig(); [usage.value, queue.value] = await Promise.all([api("/api/v1/admin/ai/usage"), api("/api/v1/admin/smtp/queue")]); await loadErrors(); await loadDepartments(); } catch (e) { error.value = e.message; } }
    async function backup() { try { status.value = "Backup download is being prepared."; const response = await fetch("/api/v1/admin/backups", { method:"POST", headers:{"X-CSRF-Token":await getCsrfToken()},credentials: "same-origin" }); if (!response.ok) throw new Error(`Request failed (${response.status})`); const link = document.createElement("a"); link.href = URL.createObjectURL(await response.blob()); link.download = "intranet-backup.zip"; link.click(); URL.revokeObjectURL(link.href); } catch (e) { error.value = e.message; } }
    async function mailAction(item, action) { try { await api(`/api/v1/admin/smtp/queue/${item.id}${action === "retry" ? "/retry" : ""}`, { method: action === "retry" ? "POST" : "DELETE", body: action === "retry" ? {} : undefined }); await load(); } catch (e) { error.value = e.message; } }
    async function rotate(event) { event.preventDefault(); try { await api(`/api/v1/admin/vault/accounts/${encodeURIComponent(accountId.value)}/rotate`, { method: "POST", body: {} }); status.value = "Credential rotation queued."; } catch (e) { error.value = e.message; } }
    onMounted(load);
    return () => h("section", [h("h1", "Administration"), error.value ? h("p", { class: "error", role: "alert" }, error.value) : null, status.value ? h("p", { role: "status" }, status.value) : null,
      user.value?.roles?.includes("GlobalAdmin") ? h(Jobs, { admin:true }) : null,
      user.value?.roles?.includes("GlobalAdmin") ? h(Integrations) : null,
      user.value?.roles?.includes("GlobalAdmin") ? h(Skills, { admin:true }) : null,
      user.value?.roles?.includes("GlobalAdmin") ? h(Connectors) : null,
      user.value?.roles?.includes("GlobalAdmin") ? h(Accounts) : null,
      usage.value ? h("article", { class: "card" }, [h("h2", "AI usage"), h("p", `${usage.value.totalRequests} requests · ${usage.value.totalTokens} tokens`), h("ul", (usage.value.byProvider ?? []).map(item => h("li", `${item.provider}: ${item.requests} requests`)))]) : null,
      h("article", { class: "card" }, [h("h2", "Mail queue"), h("div", { class: "table-scroll" }, h("table", { class: "data-table" }, [h("thead", h("tr", ["Created", "Subject", "Status", "Actions"].map(text => h("th", text)))), h("tbody", queue.value.map(item => h("tr", [h("td", new Date(item.createdUtc).toLocaleString()), h("td", item.subject), h("td", item.status), h("td", [item.status === "DeadLetter" || item.status === "Bounced" ? h("button", { class: "button", onClick: () => mailAction(item, "retry") }, "Retry") : null, ["Queued", "Retrying"].includes(item.status) ? h("button", { class: "button", onClick: () => mailAction(item, "cancel") }, "Cancel") : null])])))]))]),
      h("form", { class: "toolbar card", onSubmit: rotate }, [h("label", { for: "account-id" }, "Managed database account ID"), h("input", { id: "account-id", value: accountId.value, onInput: event => accountId.value = event.target.value, required: true, pattern: "[0-9a-fA-F-]{36}" }), h("button", { class: "button", type: "submit" }, "Rotate credentials")]),
      h("button", { class: "button primary", onClick: backup }, "Download backup"),
      errorLoading.value ? h("p", { role: "status" }, "Loading error logs…") : null,
      h("article", { class: "card section-space" }, [h("h2", "Error Logs"), h("div", { class: "toolbar" }, [
        h("input", { type: "search", value: errorCorr.value, placeholder: "Correlation ID", "aria-label": "Correlation ID", onInput: event => { errorCorr.value = event.target.value; errorPage.value = 1; } }),
        h("input", { type: "datetime-local", value: errorFrom.value, "aria-label": "From", onInput: event => { errorFrom.value = event.target.value; errorPage.value = 1; } }),
        h("input", { type: "datetime-local", value: errorTo.value, "aria-label": "To", onInput: event => { errorTo.value = event.target.value; errorPage.value = 1; } }),
        h("select", { value: String(errorPageSize.value), "aria-label": "Page size", onChange: event => { errorPageSize.value = event.target.value; errorPage.value = 1; } }, [25, 50, 100].map(size => h("option", { value: String(size) }, String(size)))),
        h("button", { class: "button", onClick: loadErrors }, "Refresh")
      ]),
      h("div", { class: "table-scroll" },
        h("table", { class: "data-table" }, [
          h("thead",
            h("tr", ["Occurred", "CorrelationId", "Category", "Severity", "ExceptionType", "RedactedMessage", "StackFingerprint"]
              .map(text => h("th", text))))
          ,
          h("tbody",
            errors.value.map(record =>
              h("tr", { key: record.id }, [
                h("td", new Date(record.occurredAt).toLocaleString()),
                h("td", { class: "muted", title: record.correlationId }, record.correlationId),
                h("td", record.category),
                h("td", record.severity),
                h("td", { class: "muted" }, record.exceptionType),
                h("td", record.redactedMessage),
                h("td", { class: "muted", title: record.stackFingerprint }, record.stackFingerprint?.slice(0, 16))
              ])))
        ])
      ),
      h("div", { class: "toolbar" }, [
        h("button", { class: "button", disabled: errorPage.value <= 1, onClick: () => { errorPage.value = Math.max(1, errorPage.value - 1); loadErrors(); } }, "Previous"),
        h("span", `Page ${errorPage.value}`),
        h("button", { class: "button", disabled: errors.value.length < errorPageSize.value, onClick: () => { errorPage.value = errorPage.value + 1; loadErrors(); } }, "Next")
      ])
    ]),
      h("article", { class: "card section-space" }, [h("h2", "Departments"), h("div", { class: "toolbar" }, [h("input", { type: "search", value: deptName.value, placeholder: "Department name", "aria-label": "Department name", onInput: event => deptName.value = event.target.value }), h("input", { type: "text", value: deptSiteId.value, placeholder: "Site ID (optional)", "aria-label": "Site ID", onInput: event => deptSiteId.value = event.target.value }), h("button", { class: "button", disabled: deptLoading.value, onClick: saveDepartment }, deptEditing.value ? "Update department" : "Add department"), deptEditing.value ? h("button", { class: "button", onClick: cancelEdit }, "Cancel") : null]), h("div", { class: "table-scroll" }, h("table", { class: "data-table" }, [h("thead", h("tr", ["Name", "Site ID", "Actions"].map(text => h("th", text)))), h("tbody", departments.value.map(dept => h("tr", { key: dept.id }, [h("td", dept.name), h("td", { class: "muted" }, dept.siteId ?? "—"), h("td", [deptEditing.value?.id === dept.id ? null : h("button", { class: "button", onClick: () => editDepartment(dept) }, "Edit"), " ", h("button", { class: "button", onClick: () => deleteDepartment(dept.id) }, "Delete")])])))]))]),
      h("article", { class: "card section-space" }, [
        h("h2", "Core database"),
        h("p", { class:"muted" }, "For a server move, restore the core and content databases. Set the same SECRETS_MASTER_KEY on the destination and select the restored core database. Reuse your HTTPS host or add its replacement to Allowed HTTPS hosts."),
        dbManaged.value ? h("p", { class: "muted" }, "The deployment manages the database connection.") : h("div", { class: "toolbar" }, [
          h("input", { type: "password", autocomplete: "off", value: dbConnectionString.value, placeholder: "Connection string", "aria-label": "Connection string", onInput: event => dbConnectionString.value = event.target.value }),
          h("select", { value: dbProvider.value, "aria-label": "Provider", onChange: event => dbProvider.value = event.target.value }, ["Sqlite", "Postgres", "SqlServer", "MySql"].map(value => h("option", { value }, value))),
          h("button", { class: "button", disabled: dbLoading.value, onClick: saveDatabaseConfig }, dbConfigured.value ? "Reconfigure database" : "Configure database")
        ]),
        dbConfigured.value
          ? h("p", { class: "muted" }, `Database configured (${dbProvider.value}).`)
          : h("p", { class: "error" }, "Database not configured.")
      ])
    ]);
  }
};
