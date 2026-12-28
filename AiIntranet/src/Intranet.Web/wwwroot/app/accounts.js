import { h, onMounted, ref } from "vue";
import { api } from "./api.js";
import { state } from "./state.js";
import { field, grid, check, button, select, note, alert, form, row, save, table } from "./ui.js";

export const Accounts = {
  setup() {
    const database = ref({provider:"Sqlite"}), databases = ref([]);
    const hosts = ref([]), member = ref({}), host = ref({port:443}), busy = ref(false);
    const error = ref(""), status = ref("");
    async function run(task) {
      busy.value = true;
      status.value = error.value = "";
      try { await task(); } catch(e) { error.value = e.message; }
      finally { busy.value = false; }
    }
    const refresh = async () => hosts.value = await api("/api/v1/admin/settings/hosts");
    async function listDatabases() { databases.value = await api("/api/v1/admin/content-databases"); }
    onMounted(() => run(async () => { await refresh(); await listDatabases(); }));
    const register = () => run(async () => {
      await api("/api/v1/admin/settings/databases",{method:"POST",body:database.value});
      database.value = {provider:"Sqlite"};
      status.value = "Content database registered. It is available when creating a site.";
      await listDatabases();
    });
    const create = () => run(async () => {
      const user = await api("/api/v1/admin/settings/members",{method:"POST",body:member.value});
      member.value = {};
      status.value = user.userName + " created. Use Permissions on a site to assign a group.";
    });
    const allowHost = () => run(async () => {
      await api("/api/v1/admin/aam",{method:"POST",body:{...host.value,zone:"Intranet",isCanonical:false,redirectToCanonical:false}});
      host.value = {port:443};
      await refresh();
    });
    const remove = id => run(async () => {
      await api("/api/v1/admin/aam/" + id,{method:"DELETE"});
      await refresh();
    });
    return () => h("article",{class:"card editor"},[
      h("h2","Members and access"),
      h("details",[h("summary","Create a local member"), form(create,[
        note("New members have no administrator rights. Grant site access through the appropriate permission group."),
        grid(field(member.value,"userName","Username",{required:true,maxlength:120,autocomplete:"off"}),
          field(member.value,"email","Email",{type:"email"}),
          field(member.value,"password","Password",{type:"password",required:true,minlength:12,autocomplete:"new-password"})),
        row(save("Create member",busy.value))
      ])]),
      h("details",[h("summary","Content databases"),form(register,[
        ...databases.value.map(d => h("strong",d.name + (d.isDefault ? " · Default" : ""))),
        note("Register a dedicated database for new sites. The application installs its tables and stores the connection in the encrypted vault. Production server databases require PostgreSQL SSL Mode=VerifyFull, MySQL SslMode=VerifyFull, or SQL Server Encrypt=Mandatory/Strict with TrustServerCertificate=False."),
        grid(field(database.value,"name","Display name",{required:true}),
          select(database.value,"provider","Database engine",["Sqlite","SqlServer","Postgres","MySql"]),
          field(database.value,"connectionString",database.value.provider === "Sqlite" ? "Database file name" : "Connection string",
            {type:"password",required:true,autocomplete:"new-password"})),
        row(save("Register content database",busy.value))
      ])]),
      h("details",[h("summary","Allowed HTTPS hosts"),form(allowHost,[
        note("Add the DNS name users will use to open this intranet and its WebDAV libraries."),
        grid(field(host.value,"hostName","DNS name",{required:true,placeholder:"intranet.company.com"}),
          field(host.value,"port","TLS port",{required:true,type:"number",min:1,max:65535})),
        row(save("Allow host",busy.value)),
        ...hosts.value.map(m => row(m.hostName + ":" + m.port,m.zone,
          !m.isCanonical && button("Remove",() => remove(m.id),"danger",busy.value || m.hostName === location.hostname)))
      ])]),
      alert(error.value),status.value && h("p",{role:"status"},status.value)
    ]);
  }
};

export const Tokens = {
  setup() {
    const user = ref(), items = ref([]), values = ref({days:30}), token = ref(""), error = ref(""), busy = ref(false);
    const root = "/api/v1/auth/pats";
    const refresh = async () => items.value = await api(root);
    async function run(task) {
      busy.value = true;
      error.value = "";
      try { await task(); await refresh(); } catch(e) { error.value = e.message; }
      finally { busy.value = false; }
    }
    onMounted(() => run(async () => user.value = await api("/api/v1/auth/me")));
    const create = () => run(async () => {
      const request = { siteId:values.value.siteId, scopes:[values.value.write ? "Api:Write" : "Api:Read"],
        expiresUtc:new Date(Date.now() + values.value.days * 86400000).toISOString() };
      token.value = (await api(root,{method:"POST",body:request})).token;
    });
    const revoke = id => run(async () => {
      await api(root + "/" + id,{method:"DELETE"});
      token.value = "";
    });
    return () => h("section",[
      h("h1","Profile and access tokens"),note(user.value?.name ?? ""),
      form(create,[
        h("h2","New API token"),
        grid(select(values.value,"siteId","Site",(state.navigation?.sites || []).map(site => [site.id,site.title])),
          field(values.value,"days","Valid for (days)",{type:"number",min:1,max:365,required:true})),
        check(values.value,"write","Allow API updates using my permissions"),row(save("Create token",busy.value)),
        token.value && note("Store this token securely. It is shown only once."),
        token.value && h("code",{class:"copy"},token.value)
      ]),
      alert(error.value),h("h2","Active API and WebDAV tokens"),
      items.value.length ? table(["Prefix","Site","Scope","Expires","Action"],items.value.map(t => [
        t.prefix,state.navigation?.sites?.find(s => s.id === t.siteId)?.title || t.siteId || "All sites",t.scopes,
        t.expiresUtc ? new Date(t.expiresUtc).toLocaleDateString() : "No expiry",button("Revoke",() => revoke(t.id),"danger",busy.value)
      ])) : note("No active tokens.")
    ]);
  }
};
