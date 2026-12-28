import { h, ref, onMounted } from "vue";
import { api } from "./api.js";
import { field, grid, check, select, button, row, save, alert, note, form, split } from "./ui.js";

const root = "/api/v1/admin/settings";
const titles = { Microsoft: "Microsoft Entra ID", Google: "Google", Oidc: "OpenID Connect", OAuth2: "OAuth 2.0",
  bedrock: "Amazon Bedrock", openai: "OpenAI", grok: "Grok", groq: "Groq", claude: "Claude", deepseek: "DeepSeek", gemini: "Gemini", ollama: "Ollama" };
export const Integrations = {
  setup() {
    const state = ref(), tab = ref("login"), index = ref(0), model = ref({}), error = ref(""), message = ref(""), busy = ref(false);
    function choose(section, i = 0) {
      tab.value = section;
      index.value = i;
      const item = section === "smtp" || section === "malware" || section === "uploads" ? state.value[section]
        : state.value[section][i];
      model.value = { ...item, domains: item.allowedRecipientDomains?.join(", "), models: item.allowedModels?.join(", "),
        allowedExt: item.allowedExtensions?.join(", "), blockedExt: item.blockedExtensions?.join(", ") };
      message.value = error.value = "";
    }
    async function load() {
      state.value = await api(root);
      choose(tab.value, index.value);
    }
    onMounted(() => load().catch(e => error.value = e.message));
    async function submit() {
      busy.value = true;
      message.value = error.value = "";
      const m = model.value;
      try {
        let url = root + "/" + tab.value;
        let body;
        if (tab.value === "login") body = { enabled: m.enabled, provider: m };
        if (tab.value === "smtp") body = { ...m, allowedRecipientDomains: split(m.domains) };
        if (tab.value === "malware") body = { ...m };
        if (tab.value === "uploads") body = { allowedExtensions: split(m.allowedExt), blockedExtensions: split(m.blockedExt), maxUploadBytes: Number(m.maxUploadBytes) };
        if (tab.value === "ai") {
          url += "/" + m.id;
          body = { ...m, allowedModels: split(m.models) };
        }
        await api(url, { method: "PUT", body });
        await load();
        message.value = "Settings saved.";
      } catch (e) { error.value = e.message; }
      finally { busy.value = false; }
    }
    function credential(m, key, label) {
      return field(m, key, label, { type: "password", autocomplete: "new-password", maxlength: 8192,
        placeholder: m.hasSecret ? "Saved in vault · leave blank to keep" : "Enter credential" });
    }
    function login(m) {
      const oauth = m.type === "OAuth2";
      return [
        note("Register this redirect URI with the provider."),
        h("code", { class: "copy" }, location.origin + m.callbackPath),
        grid(field(m, "displayName", "Sign-in label", { placeholder: titles[m.type] }),
          m.type === "Microsoft" && field(m, "tenantId", "Tenant ID or domain", { required: m.enabled }),
          m.type === "Oidc" && field(m, "authority", "Issuer URL", { type: "url", required: m.enabled }),
          ...(oauth ? ["authorizationEndpoint","tokenEndpoint","userInfoEndpoint"].map((key,i) =>
            field(m, key, ["Authorization URL","Token URL","User profile URL"][i], { type: "url", required: m.enabled })) : []),
          oauth && field(m, "scopes", "Scopes", { placeholder: "profile email" }),
          oauth && field(m, "subjectClaim", "User ID field", { placeholder: "id" }),
          oauth && field(m, "emailClaim", "Email field", { placeholder: "email" }),
          field(m, "clientId", "Client ID", { required: m.enabled }), credential(m, "clientSecret", "Client secret")),
        row(check(m, "autoProvision", "Create accounts at first sign-in"),
          (m.type === "Oidc" || oauth) && check(m, "requireVerifiedEmail", "Require verified email for new accounts"))
      ];
    }
    function smtp(m) {
      return grid(field(m, "host", "SMTP host", { required: true }), field(m, "port", "Port", { type: "number", min: 1, max: 65535, required: true }),
        select(m, "security", "Connection security", [["StartTls","STARTTLS"],["SslOnConnect","TLS on connect"]]),
        field(m, "fromName", "Sender name"), field(m, "fromAddress", "Sender address", { type: "email", required: true }),
        field(m, "domains", "Allowed recipient domains", { placeholder: "company.com, partner.org", required: true }),
        field(m, "userName", "Username", { autocomplete: "off" }), credential(m, "password", "SMTP password"));
    }
    function ai(m) {
      return grid(field(m, "baseUrl", "Base URL", { type: "url", required: true }),
        field(m, "models", "Allowed model IDs", { required: m.enabled, placeholder: "Comma-separated names" }),
        m.id !== "ollama" && credential(m, "apiKey", "API key"));
    }
    function malware(m) {
      return [
        grid(field(m, "host", "ClamAV host", { required: m.enabled }),
          field(m, "port", "ClamAV port", { type: "number", min: 1, max: 65535, required: m.enabled }),
          field(m, "timeoutSeconds", "Scanner timeout (seconds)", { type: "number", min: 1, max: 300, required: m.enabled })),
        check(m, "allowUploadWhenUnavailable", "Allow document uploads when the antivirus service is unavailable",true),
        note("When enabled, the administrator explicitly accepts the risk that uploaded documents are not scanned. Extension, signature, quarantine, quota, and malware-scan policy audit checks still run.")
      ];
    }
    function uploads(m) {
      return [
        grid(field(m, "allowedExt", "Allowed extensions (whitelist)", { placeholder: ".pdf, .docx, .png, .mp4" }),
          field(m, "blockedExt", "Blocked extensions (blacklist)", { placeholder: ".exe, .dll, .ps1, .bat" }),
          field(m, "maxUploadBytes", "Max upload size (bytes)", { type: "number", min: 1, max: 10737418240, required: true })),
        note("Blocked extensions always take precedence over allowed extensions. Leave the whitelist empty to allow any non-blocked extension. Known formats still undergo magic-byte signature validation.")
      ];
    }
    return () => {
      if (!state.value) return alert(error.value) || note("Loading connections…");
      const m = model.value, items = state.value[tab.value];
      return form(submit, [
        h("h2", "Connections"),
        note("Default sign-in method · " + state.value.defaultLogin),
        row(...[["login","Sign-in"],["smtp","SMTP mail"],["malware","Malware scan"],["uploads","File extensions"],["ai","AI providers"]].map(([key,label]) =>
          button(label, () => choose(key), tab.value === key ? "active" : "", busy.value))),
        Array.isArray(items) && row(...items.map((item,i) => button((item.enabled ? "● " : "") + titles[item.type || item.id],
          () => choose(tab.value,i), i === index.value ? "active" : "", busy.value))),
        tab.value !== "uploads" && check(m, "enabled", tab.value === "malware" ? "Enable malware scanning" : "Enable " + (titles[m.type || m.id] || "mail delivery")),
        ...(tab.value === "login" ? login(m) : tab.value === "smtp" ? smtp(m) : tab.value === "malware" ? malware(m) : tab.value === "uploads" ? uploads(m) : ai(m)),
        note("Credentials are encrypted in the database vault. Changing the destination or account requires a new credential."),
        alert(error.value), row(save("Save settings", busy.value), h("span", { role: "status" }, message.value))
      ]);
    };
  }
};
