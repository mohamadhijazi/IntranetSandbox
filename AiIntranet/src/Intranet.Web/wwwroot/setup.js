import { mountEntryPreferences, tr } from "./appearance.js";
mountEntryPreferences();
import { createApp, h, nextTick, onMounted, reactive, ref } from "/vendor/vue/vue.esm-browser.prod.js";

const databases = {
  Sqlite: ["SQLite", "Local file", "intranet.db"],
  Postgres: ["PostgreSQL", "Database server", "Host=db.example.org;Database=intranet;Username=…;Password=…;SSL Mode=VerifyFull"],
  SqlServer: ["SQL Server", "Microsoft SQL Server", "Server=db.example.org;Database=intranet;User ID=…;Password=…;Encrypt=Mandatory;TrustServerCertificate=False"],
  MySql: ["MySQL", "MySQL or MariaDB", "Server=db.example.org;Database=intranet;User ID=…;Password=…;SslMode=VerifyFull"]
};
const providers = {
  Local: "Basic authentication (local membership)",
  Microsoft: "Microsoft Entra ID / Microsoft account",
  Google: "Google",
  Oidc: "OpenID Connect",
  OAuth2: "OAuth 2.0",
  Ldap: "LDAP / Active Directory",
  Saml: "SAML 2.0"
};
const steps = ["Database", "Authentication", "Administrator"];

createApp({
  setup() {
    const step = ref(-1), busy = ref(false), error = ref(""), heading = ref(null);
    const engine = ref("Sqlite"), connection = ref("intranet.db"), showConnection = ref(false);
    const admin = reactive({ userName: "", email: "", password: "", confirmation: "" });
    const auth = ref({ type: "Local" });
    const choices = reactive({ ...providers });
    let token, created = false;

    function moveTo(index) {
      error.value = "";
      step.value = index;
      nextTick(() => heading.value?.focus());
    }

    async function request(path, body) {
      const response = await fetch("/api/v1/setup/" + path, {
        method: body ? "POST" : "GET", credentials: "same-origin", cache: "no-store",
        headers: body ? { "Content-Type": "application/json", "X-Setup-Token": token } : {},
        body: body ? JSON.stringify(body) : undefined
      });
      const data = await response.json().catch(() => ({}));
      if (!response.ok) throw new Error(data.message || data.title || "Setup request failed. Please retry.");
      if (data.setupToken) token = data.setupToken;
      return data;
    }

    async function run(action) {
      if (busy.value) return;
      busy.value = true;
      error.value = "";
      try { await action(); }
      catch (exception) {
        error.value = exception instanceof TypeError ? "Cannot reach the setup service. Check your connection and retry." : exception.message;
      } finally { busy.value = false; }
    }

    function resume(data) {
      if (data.provider) engine.value = data.provider;
      for (const provider of data.configuredProviders ?? []) {
        choices["configured/" + provider.id] = provider.name + " (server configuration)";
      }
      if (data.step === "complete") moveTo(3);
      else if (data.step === "configure-authentication") moveTo(1);
      else if (data.step === "configure-database") moveTo(0);
      else throw new Error("Cannot determine the installation status. Retry setup.");
    }

    const load = () => run(async () => resume(await request("status")));
    onMounted(load);

    function selectProvider(type) {
      auth.value = type.startsWith("configured/")
        ? { type: "Configured", scheme: type.slice("configured/".length) }
        : { type, autoProvision: type !== "Local" };
      if (type === "Microsoft") auth.value.tenantId = "common";
      if (["Oidc", "OAuth2"].includes(type)) auth.value.requireVerifiedEmail = true;
      if (type === "Ldap") Object.assign(auth.value, { tlsMode: "Ldaps", port: 636 });
      error.value = "";
    }

    function submit(event) {
      event.preventDefault();
      run(async () => {
        if (step.value === 0) {
          const result = await request("database", { provider: engine.value, connectionString: connection.value.trim() });
          connection.value = "";
          resume(result);
        } else if (step.value === 1) {
          moveTo(2);
        } else {
          if (admin.password !== admin.confirmation) throw new Error("The passwords do not match.");
          if (!admin.userName.trim() || !admin.password.trim()) throw new Error("Enter a username and password.");
          const result = await request("admin", {
            authentication: auth.value, userName: admin.userName.trim(), password: admin.password,
            email: admin.email.trim() || null
          });
          admin.password = admin.confirmation = "";
          delete auth.value.clientSecret;
          created = true;
          resume(result);
        }
      });
    }

    function field(model, key, label, attributes = {}, hint = "") {
      const id = "setup-" + key;
      return h("div", { key, class: "field" }, [
        h("label", { for: id }, tr(label)),
        h("input", {
          id, name: key, required: true, autocomplete: "off", spellcheck: false,
          value: model[key] ?? "", "aria-describedby": hint ? id + "-help" : undefined,
          onInput: event => model[key] = event.target.type === "number" ? event.target.valueAsNumber : event.target.value,
          ...attributes
        }),
        hint && h("small", { id: id + "-help" }, tr(hint))
      ]);
    }

    function checkbox(model, key, label) {
      return h("label", { class: "check", key }, [
        h("input", { type: "checkbox", checked: model[key], onChange: event => model[key] = event.target.checked }), tr(label)
      ]);
    }

    function select(id, label, choices, value, change) {
      return h("div", { class: "field", key: id }, [
        h("label", { for: id }, tr(label)),
        h("select", { id, value, onChange: event => change(event.target.value) },
          Object.entries(choices).map(([key, text]) => h("option", { value: key }, tr(text))))
      ]);
    }

    function databaseFields() {
      const sqlite = engine.value === "Sqlite";
      return [
        h("p", "Choose where AI Intranet will store accounts, settings and content."),
        h("fieldset", { class: "engines" }, [
          h("legend", "Database provider"),
          ...Object.entries(databases).map(([id, [name, detail]]) =>
            h("label", { key: id, class: ["choice", { selected: engine.value === id }] }, [
              h("input", { type: "radio", name: "provider", value: id, checked: engine.value === id, onChange: () => {
                engine.value = id;
                connection.value = id === "Sqlite" ? "intranet.db" : "";
                showConnection.value = false;
                error.value = "";
              } }),
              h("span", [h("strong", name), h("small", tr(detail))])
            ]))
        ]),
        h("div", { class: "field" }, [
          h("label", { for: "connection" }, sqlite ? "Database file name" : "Connection string"),
          h("div", { class: "input-row" }, [
            h("input", { id: "connection", key: engine.value, name: "connectionString", type: sqlite || showConnection.value ? "text" : "password",
              value: connection.value, required: true, autocomplete: "off", spellcheck: false, maxlength: sqlite ? 128 : 8192,
              placeholder: databases[engine.value][2], "aria-describedby": "connection-help", onInput: event => connection.value = event.target.value }),
            !sqlite && h("button", { type: "button", "aria-pressed": showConnection.value, onClick: () => showConnection.value = !showConnection.value }, showConnection.value ? "Hide" : "Show")
          ]),
          h("small", { id: "connection-help" }, sqlite
            ? "Use a .db, .sqlite or .sqlite3 file in the server’s data folder. SQLite creates it if needed."
            : "Use an existing database with permission to create tables and indexes. Example " + databases[engine.value][2])
        ]),
        h("p", { class: "note" }, "Continuing initializes the schema and saves this database. An existing installation goes directly to sign-in.")
      ];
    }

    function currentChoice() {
      return auth.value.type === "Configured" ? "configured/" + auth.value.scheme : auth.value.type;
    }

    function authenticationFields() {
      const a = auth.value;
      const fields = [
        h("p", "Select the default sign-in method for your organization."),
        select("auth-provider", "Authentication provider", choices, currentChoice(), selectProvider)
      ];
      if (a.type === "Local") return [...fields, h("p", { class: "note" },
        "Members sign in with a username and password managed by AI Intranet. No external service is required.")];
      if (a.type === "Configured") return [...fields, h("p", { class: "note" },
        "Sign-in will use the existing server settings. The first administrator will also have a local password for recovery.")];

      fields.push(field(a, "displayName", "Sign-in label (optional)", { required: false, maxlength: 100, placeholder: providers[a.type] }));
      if (["Microsoft", "Google", "Oidc", "OAuth2"].includes(a.type)) {
        if (a.type === "Microsoft") fields.push(field(a, "tenantId", "Microsoft audience or tenant", { maxlength: 253 },
          "Use common for work, school, Outlook, Hotmail, Live and Microsoft accounts using a Gmail address. Use consumers for personal accounts only. The app registration must allow the matching account types."));
        if (a.type === "OAuth2") fields.push(
          field(a, "authorizationEndpoint", "Authorization URL", { type: "url" }),
          field(a, "tokenEndpoint", "Token URL", { type: "url" }),
          field(a, "userInfoEndpoint", "User profile URL", { type: "url" }),
          field(a, "scopes", "Scopes", { required: false, placeholder: "profile email" }),
          field(a, "subjectClaim", "User ID field", { required: false, placeholder: "id" })
        );
        if (a.type === "Oidc") fields.push(field(a, "authority", "Authority URL", { type: "url", pattern: "https://.+", placeholder: "https://identity.example.org" }));
        fields.push(
          field(a, "clientId", "Client ID", { maxlength: 512 }),
          field(a, "clientSecret", "Client secret", { type: "password", autocomplete: "new-password", maxlength: 8192 },
            "Requires SECRETS_MASTER_KEY on the server."),
          h("p", { class: "note" }, ["Register this redirect URI with your provider", h("code", location.origin + (a.type === "OAuth2" ? "/signin-admin-oauth2" : "/signin-intranet"))])
        );
        if (["Oidc","OAuth2"].includes(a.type)) fields.push(checkbox(a, "requireVerifiedEmail", "Require a verified email for new members"));
      } else if (a.type === "Ldap") {
        fields.push(
          field(a, "host", "Directory host", { placeholder: "directory.example.org" }),
          h("div", { class: "pair" }, [
            select("tls", "Transport security", { Ldaps: "LDAPS", StartTls: "StartTLS" }, a.tlsMode, mode => {
              a.tlsMode = mode; a.port = mode === "Ldaps" ? 636 : 389;
            }),
            field(a, "port", "Port", { type: "number", min: 1, max: 65535 })
          ]),
          field(a, "userDnTemplate", "Username template", { placeholder: "{0}@example.org", maxlength: 1024 }, "Use {0} once for the submitted username.")
        );
      } else if (a.type === "Saml") {
        fields.push(
          field(a, "serviceProviderEntityId", "Service provider entity ID", { type: "url", pattern: "https://.+", placeholder: "https://intranet.example.org/Saml2" }),
          field(a, "identityProviderEntityId", "Identity provider entity ID", { maxlength: 2048 }),
          field(a, "metadataLocation", "Metadata URL", { type: "url", pattern: "https://.+", placeholder: "https://identity.example.org/metadata" }),
          h("p", { class: "note" }, ["Assertion consumer service URL", h("code", location.origin + "/Saml2/Acs")]),
          checkbox(a, "trustEmailClaim", "Trust this provider to verify email ownership")
        );
      }
      fields.push(checkbox(a, "autoProvision", "Create member accounts on first sign-in"),
        h("small", a.autoProvision ? "New members receive no administrator roles." : "Only linked accounts can use this provider until automatic creation is enabled."),
        h("p", { class: "note" }, "The first administrator will also have a local password for recovery."));
      return fields;
    }

    function administratorFields() {
      return [
        h("p", "This local account will have full administrative access to AI Intranet."),
        field(admin, "userName", "Username", { autocomplete: "username", maxlength: 120 }),
        field(admin, "email", "Email (optional)", { type: "email", autocomplete: "email", required: false, maxlength: 254 }),
        field(admin, "password", "Password", { type: "password", autocomplete: "new-password", minlength: 12, maxlength: 1024 }, "Use at least 12 characters."),
        field(admin, "confirmation", "Confirm password", { type: "password", autocomplete: "new-password", maxlength: 1024 })
      ];
    }

    function sidebar() {
      const details = [databases[engine.value]?.[0], choices[currentChoice()], admin.userName];
      return h("aside", [
        h("div", { class: "brand" }, [h("span", { class: "mark", "aria-hidden": "true" }), "AI Intranet"]),
        h("ol", { "aria-label": "Setup progress" }, steps.map((name, index) => {
          const done = step.value > index;
          return h("li", { key: name, "aria-current": index === step.value ? "step" : undefined, class: { done } }, [
            h("span", { class: "number" }, done ? "✓" : index + 1),
            h("span", [tr(name), done && createdOrEditing() && h("small", tr(details[index]))])
          ]);
        }))
      ]);
    }

    function createdOrEditing() { return step.value !== 3 || created; }

    function content() {
      const index = step.value;
      const title = ["Choose a database", "Configure authentication", "Create the first administrator", "Setup complete"][index] || "Infrastructure setup";
      return h("section", { class: "panel" }, [
        h("div", { class: "eyebrow" }, index >= 0 && index < 3 ? tr("Infrastructure setup · Step {n} of 3",{n:index+1}) : "AI Intranet"),
        h("h1", { ref: heading, tabindex: -1 }, tr(title)),
        index === -1 ? (busy.value ? h("p", { role: "status" }, "Reading installation status…") : [
          h("p", { class: "error", role: "alert" }, tr(error.value)), h("button", { class: "primary", onClick: load }, "Retry")
        ]) : index === 3 ? [
          h("p", created ? "Your administrator account is ready. Sign in with the local username and password you just created." : "This installation is already configured."),
          h("a", { class: "primary", href: created ? "/login?local=1" : "/login" }, "Go to sign in")
        ] : h("form", { key: index, onSubmit: submit }, [
          h("fieldset", { class: "fields", disabled: busy.value }, [
            ...[databaseFields, authenticationFields, administratorFields][index](),
            error.value && h("p", { class: "error", role: "alert" }, tr(error.value)),
            h("div", { class: "actions" }, [
              index === 2 && h("button", { type: "button", onClick: () => moveTo(1) }, "Back"),
              h("button", { type: "submit", class: "primary", "aria-busy": busy.value },
                busy.value ? (index === 0 ? "Initializing…" : "Saving…") : tr(["Set up database", "Continue", "Create administrator"][index]))
            ])
          ])
        ])
      ]);
    }
    return () => [sidebar(), content()];
  }
}).mount("#setup");
