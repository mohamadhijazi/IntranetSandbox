import { h, ref, onMounted } from "vue";
import { api } from "./api.js";
import { alert, button, check, field, form, grid, note, row, save, select, table } from "./ui.js";

const blank = () => ({ name:"", slug:"", kind:"REST", baseUrl:"", authentication:"None",
  userName:"", headerName:"", tokenUrl:"", clientId:"", scopes:"", secret:"", enabled:false, allowedGroupIds:[],
  operationsJson:JSON.stringify([{name:"read",method:"GET",path:"/resource",
    queryFields:{},requestFields:{},responsePath:"",responseFields:{}}],null,2) });

export const Connectors = {
  props:["scopeUrl","scopeTitle","close"],
  setup(props) {
    const scopes = ref([]), scope = ref(""), items = ref([]), groups = ref([]);
    const model = ref(null), busy = ref(false), error = ref(""), message = ref("");
    const current = () => scopes.value.find(s => s.apiUrl === scope.value);
    const walk = async (entry, depth = 0) => {
      scopes.value.push({apiUrl:entry.apiUrl, label:"  ".repeat(depth) + entry.title});
      for (const child of entry.subsites || []) {
        const tree = await api(child.apiUrl + "/tree");
        await walk(tree, depth + 1);
      }
    };
    async function loadSites() {
      if (props.scopeUrl) {
        scopes.value = [{apiUrl:props.scopeUrl,label:props.scopeTitle || "Current site"}];
        scope.value = props.scopeUrl;
        await load();
        return;
      }
      scopes.value = [];
      for (const site of (await api("/api/v1/me/navigation")).sites || []) await walk(site);
      scope.value = scopes.value[0]?.apiUrl || "";
      await load();
    }
    async function load() {
      if (!scope.value) { items.value = []; groups.value = []; return; }
      [items.value, groups.value] = await Promise.all([
        api(scope.value + "/connectors/manage"), api(scope.value + "/groups")
      ]);
    }
    function edit(item) {
      model.value = item ? {...item, secret:"", operationsJson:JSON.stringify(item.operations,null,2)} : blank();
      error.value = message.value = "";
    }
    async function submit() {
      busy.value = true; error.value = message.value = "";
      try {
        const m = model.value;
        const operations = JSON.parse(m.operationsJson);
        if (!Array.isArray(operations)) throw new Error("Operations must be a JSON array.");
        const body = {...m, operations, secret:m.secret || null};
        delete body.operationsJson; delete body.hasSecret; delete body.apiUrl; delete body.id;
        await api(scope.value + "/connectors" + (m.id ? "/" + m.id : ""),
          {method:m.id ? "PUT" : "POST", body});
        model.value = null;
        await load();
        message.value = "Connector saved.";
      } catch (e) { error.value = e.message; }
      finally { busy.value = false; }
    }
    onMounted(() => loadSites().catch(e => error.value = e.message));
    return () => h("section", {class:"card"}, [
      row(h("h2","Connectors"), button("Refresh", () => load().catch(e => error.value = e.message),"",busy.value),
        props.close && button("Back to site",props.close)),
      note("Connectors are scoped to a site or subsite. Only enabled connections are available to users, custom apps and approved jobs."),
      scopes.value.length ? select({get value(){return scope.value},set value(v){scope.value=v}},"value","Site or subsite",
        scopes.value.map(s => [s.apiUrl,s.label]), () => { model.value=null; load().catch(e => error.value=e.message); }) : note("Create a site before adding connectors."),
      current() && row(button("New connector",()=>edit(),"primary",busy.value)),
      items.value.length ? table(["Name","Type","Authentication","State","Actions"],items.value.map(c => [
        c.name,c.kind,c.authentication,c.enabled ? "Enabled" : "Disabled",button("Configure",()=>edit(c),"",busy.value)
      ])) : note("No connectors at this location."),
      model.value && form(submit,[
        h("h3",model.value.id ? "Configure connector" : "New connector"),
        grid(field(model.value,"name","Name",{required:true,maxlength:120}),
          field(model.value,"slug","URL key",{required:true,pattern:"[A-Za-z][A-Za-z0-9_-]{0,62}"}),
          select(model.value,"kind","Protocol",["REST","OData","GraphQL"]),
          field(model.value,"baseUrl","HTTPS base URL",{type:"url",required:true}),
          select(model.value,"authentication","Authentication",[["None","None"],["Bearer","Bearer token"],
            ["Basic","Basic username and password"],["ApiKey","API key header"],
            ["OAuth2ClientCredentials","OAuth 2.0 client credentials"]]),
          model.value.authentication === "Basic" && field(model.value,"userName","Username",{required:true}),
          model.value.authentication === "ApiKey" && field(model.value,"headerName","API key header",{required:true,placeholder:"X-API-Key"}),
          model.value.authentication === "OAuth2ClientCredentials" && field(model.value,"tokenUrl","HTTPS token URL",{type:"url",required:true}),
          model.value.authentication === "OAuth2ClientCredentials" && field(model.value,"clientId","Client ID",{required:true}),
          model.value.authentication === "OAuth2ClientCredentials" && field(model.value,"scopes","Scopes",{placeholder:"api.read api.write"}),
          model.value.authentication !== "None" && field(model.value,"secret","Token, password or API key",{
            type:"password",autocomplete:"new-password",maxlength:8192,
            placeholder:model.value.hasSecret ? "Saved in vault · leave blank to keep" : "Enter credential",
            required:!model.value.hasSecret
          })),
        check(model.value,"enabled","Enable for consumers"),
        h("fieldset",[h("legend","Allowed groups"),note("Leave all unchecked to allow everyone who can view this site."),
          ...groups.value.map(g =>
            h("label",{class:"check"},[h("input",{type:"checkbox",checked:model.value.allowedGroupIds.includes(g.id),
              onChange:e => model.value.allowedGroupIds = e.target.checked ? [...model.value.allowedGroupIds,g.id] : model.value.allowedGroupIds.filter(id=>id!==g.id)}),g.name]))]),
        field(model.value,"operationsJson","Operations and request/response mappings (JSON)",{rows:12,required:true}),
        note("Request fields map outgoing names to input names. Use /profile/name for a nested outgoing field. Query fields map parameter names to input names. Response fields map output names to JSON pointers such as /data/items."),
        note("For paged APIs, map a page, cursor or OData $skip query parameter from the input, then map the next cursor from the response."),
        note("Custom apps use IntranetApp.connectors.list() and IntranetApp.connectors.invoke(slug, operation, input). REST clients POST {input:{...}} to the operation URL. Credentials stay on the server."),
        alert(error.value),row(save("Save connector",busy.value),button("Cancel",()=>model.value=null,"",busy.value))
      ]),
      !model.value && alert(error.value),message.value && h("p",{role:"status"},message.value)
    ]);
  }
};

export const ConnectorRunner = {
  props:["tree","close"],
  setup(props) {
    const items = ref([]), selected = ref(""), operation = ref(""), input = ref("{}"), output = ref(null);
    const busy = ref(false), error = ref("");
    const current = () => items.value.find(c => c.id === selected.value);
    async function load() {
      items.value = await api(props.tree.apiUrl + "/connectors");
      if (!items.value.some(c => c.id === selected.value)) selected.value = "";
    }
    async function invoke() {
      busy.value = true; error.value = ""; output.value = null;
      try {
        const payload = JSON.parse(input.value);
        if (!payload || typeof payload !== "object" || Array.isArray(payload))
          throw new Error("Input must be a JSON object.");
        output.value = await api(current().apiUrl + "/operations/" + encodeURIComponent(operation.value) + "/invoke",
          {method:"POST",body:{input:payload}});
      } catch (e) { error.value = e.message; }
      finally { busy.value = false; }
    }
    onMounted(() => load().catch(e => error.value=e.message));
    return () => h("section",{class:"card"},[
      row(h("h2","Use a connector"),button("Refresh",()=>load().catch(e=>error.value=e.message),"",busy.value),
        button("Back to site",props.close)),
      note("Only connectors enabled for your account at this site appear here. Calls use your site permissions and server-side credentials."),
      items.value.length ? form(invoke,[
        grid(select({get value(){return selected.value},set value(v){selected.value=v}},"value","Connector",
          items.value.map(c => [c.id,c.name]),()=>operation.value=""),
          select({get value(){return operation.value},set value(v){operation.value=v}},"value","Operation",
            (current()?.operations || []).map(o => [o.name,o.name]))),
        field({get value(){return input.value},set value(v){input.value=v}},"value","Input JSON",{rows:8,required:true}),
        alert(error.value),row(save("Invoke",busy.value || !operation.value))
      ]) : note("No enabled connectors are available."),
      output.value !== null && h("section",[h("h3","Response"),h("pre",{class:"page-body"},JSON.stringify(output.value,null,2))]),
      !items.value.length && alert(error.value)
    ]);
  }
};
