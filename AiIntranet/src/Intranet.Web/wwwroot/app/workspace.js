import { h, ref, onMounted, onBeforeUnmount, nextTick } from "vue";
import { useRoute, useRouter } from "vue-router";
import { state } from "./state.js";
import { Assistant } from "./assistant.js";
import { Skills } from "./skills.js";
import { SaveTemplate, availableTemplates, templateKinds, templatePicker } from "./template-catalog.js";
import { api, navigation, uploadFile } from "./api.js";
import { button, link, row, grid, field, check, select, note, alert, form, save, split } from "./ui.js";
import { columns, schema } from "./columns.js";
import { Access } from "./access.js";
import { Collection } from "./collection.js";
import { mountAppSandbox, requestAppJob } from "./sandbox.js";
import { Jobs } from "./jobs.js";
import { Connectors, ConnectorRunner } from "./connectors.js";

const names = { sites:"Site", subsites:"Subsite", lists:"List", libraries:"Library", pages:"Page", apps:"Application" };
const plural = { sites:"Sites", subsites:"Subsites", lists:"Lists", libraries:"Libraries", pages:"Pages", apps:"Applications" };
const kinds = ["subsites","pages","lists","libraries","apps"];
const slugify = title => title.toLowerCase().trim().replace(/[^a-z0-9]+/g,"-").replace(/^-|-$/g,"").slice(0,63);
const post = (url, body) => api(url, { method:"POST", body });
const copy = async text => navigator.clipboard.writeText(text);

function cards(items, kind) {
  return h("div",{class:"tiles"}, items.map(item => link(item.path,[
    h("span",{class:"tile-icon"},names[kind].slice(0,1)),
    h("div", [h("strong",item.title), h("small",item.description || item.slug)]),
    item.status === "Draft" || item.hasDraft ? h("span",{class:"draft"},item.status === "Draft" ? "Draft" : "Draft update") : h("span",{class:"arrow"},"→")
  ],"tile card")));
}

export const Workspace = {
  setup() {
    const route = useRoute(), router = useRouter();
    const parts = route.path.split("/").filter(Boolean);
    let end = 2;
    while (parts[end] === "subsites" && parts[end+1]) end += 2;
    const kind = parts[end], home = !parts.length;
    const root = "/api/v1/" + parts.slice(0,end).join("/");
    const tree = ref(), record = ref(), databases = ref([]), types = ref(), providers = ref([]);
    const templates = ref([]);
    const busy = ref(false), message = ref(""), error = ref(""), panel = ref(""), model = ref({});
    const frame = ref(), preview = ref(false), ready = ref(false);
    let teardown;
    const entry = () => kind && tree.value?.[kind]?.find(item => item.slug === parts[end+1] || item.id === parts[end+1]);
    const address = () => entry()?.apiUrl || tree.value?.apiUrl || root;
    const can = action => (tree.value?.permissions || []).includes(action);
    async function run(task) {
      if (busy.value) return;
      error.value = message.value = "";
      busy.value = true;
      try { await task(); } catch (e) { error.value = e.message; }
      finally { busy.value = false; }
    }
    async function load() {
      if (home) {
        state.currentSite = null;
        state.navigation = await navigation();
        ready.value = true;
        return;
      }
      tree.value = await api(root + "/tree?preview=true");
      state.currentSite = tree.value;
      if (!kind || kind === "apps" && tree.value.chatEnabled) providers.value = (await api(root + "/ai/providers").catch(() => [])).filter(p => p.models?.length);
      if (kind && !entry()) throw new Error("This content is unavailable or you do not have access.");
      if (kind === "pages") {
        preview.value = can("ViewDraftPreview") || entry().status === "Draft";
        try { record.value = await api(address() + "?preview=" + preview.value); }
        catch(e) {
          if (e.status !== 403 || !preview.value) throw e;
          preview.value = false;
          record.value = await api(address());
        }
      }
      if (kind === "apps") {
        preview.value = entry().status === "Draft" || route.query.preview === "true" && entry().hasDraft;
        record.value = await api(address() + "?preview=" + preview.value);
      }
      ready.value = true;
      if (kind === "apps") {
        await nextTick();
        teardown?.();
        if (frame.value) teardown = mountAppSandbox(frame.value,address() + "/frame?preview=" + preview.value, async (action,args) => {
          if (action === "catalog") {
            const describe = ({id,slug,title}) => ({id,slug,title});
            const siteCrumb = tree.value.breadcrumbs?.[0];
            const siteSlug = siteCrumb?.path?.split("/").filter(Boolean).at(-1)
              || tree.value.path?.split("/").filter(Boolean)[1];
            const subsiteSlug = tree.value.subsiteId ? tree.value.slug : null;
            return {
              site: {
                id: tree.value.siteId,
                slug: siteSlug,
                title: siteCrumb?.title || tree.value.title,
                subsiteId: tree.value.subsiteId || null,
                subsiteSlug,
                path: tree.value.path,
                apiUrl: tree.value.apiUrl
              },
              lists:tree.value.lists.map(describe),
              libraries:tree.value.libraries.map(describe)
            };
          }
          if (preview.value && action.startsWith("jobs.")) throw new Error("Publish the app to manage jobs.");
          if (action.startsWith("jobs.")) return requestAppJob(api,entry(),action,args);
          if (action === "connectors.list") return api(root + "/connectors");
          if (action === "connectors.invoke") {
            const [key,operation,input] = args;
            if (typeof key !== "string" || typeof operation !== "string" || !input ||
                typeof input !== "object" || Array.isArray(input)) throw new Error("Invalid connector request");
            const available = await api(root + "/connectors");
            const connector = available.find(c => c.slug === key || c.id === key);
            if (!connector || !connector.operations.some(o => o.name === operation)) throw new Error("Connector unavailable");
            if (!window.confirm(entry().title + " wants to run " + connector.name + " / " + operation + " using your account.\n" + JSON.stringify(input).slice(0,1500))) throw new Error("Declined");
            return api(connector.apiUrl + "/operations/" + encodeURIComponent(operation) + "/invoke",
              {method:"POST",body:{input}});
          }
          const group = action.startsWith("lists.") ? "lists" : action.startsWith("libraries.") ? "libraries" : null;
          const resource = group && tree.value[group]?.find(r => r.slug === args[0] || r.id === args[0]);
          if (!resource) throw new Error("Access denied");
          if (action === "lists.read" || action === "libraries.read") {
            const options = args[1] || {};
            const skip = Number.isSafeInteger(options.skip) ? Math.max(0,options.skip) : 0;
            const take = Number.isSafeInteger(options.take) ? Math.max(1,Math.min(500,options.take)) : 100;
            return api(resource.apiUrl + "/items?skip=" + skip + "&take=" + take);
          }
          if (action === "libraries.upload") {
            const [,file,fields] = args;
            if (!(file instanceof File) || !fields || typeof fields !== "object" || Array.isArray(fields) ||
                !window.confirm("Upload " + file.name + " to " + resource.title + " as a draft?")) throw new Error("Declined");
            return uploadFile(resource.apiUrl + "/items",file,undefined,fields);
          }
          if (action !== "lists.create" && (typeof args[1] !== "string" ||
              !/^[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}$/i.test(args[1]))) throw new Error("Invalid record ID");
          if (!window.confirm(entry().title + " wants to " + action.slice(6) + " a record in " + resource.title + ".\n" +
              JSON.stringify(args.slice(1)).slice(0,1500))) throw new Error("Declined");
          if (action === "lists.create") return api(resource.apiUrl + "/items", {method:"POST",body:{fieldValues:args[1],localeValuesJson:"{}",changeNote:"Created by custom app"}});
          if (action === "lists.update") return api(resource.apiUrl + "/items/" + encodeURIComponent(args[1]), {method:"PUT",body:{fieldValues:args[2],localeValuesJson:"{}",changeNote:"Updated by custom app"}});
          if (action === "lists.publish") return api(resource.apiUrl + "/items/" + encodeURIComponent(args[1]) + "/publish", {method:"POST"});
          if (action === "lists.delete") return api(resource.apiUrl + "/items/" + encodeURIComponent(args[1]), {method:"DELETE"});
          throw new Error("Unsupported app action");
        });
      }
    }
    onMounted(async () => {
      await run(load);
      const type = route.query.create;
      if (!ready.value || kind || typeof route.query.templateId !== "string" ||
          !["sites","subsites","lists","libraries"].includes(type)) return;
      if (home ? type === "sites" && state.navigation.canCreateSite :
          type !== "sites" && can(type === "subsites" ? "ManageSite" : "ManageList"))
        open(type,false,route.query.templateId);
    });
    onBeforeUnmount(() => teardown?.());
    function close(reload) {
      panel.value = "";
      error.value = "";
      if (reload) run(load);
    }
    function open(type, editing = false, selectedId = null) {
      run(async () => {
        if (templateKinds[type]) templates.value = await availableTemplates(type);
        if (type === "sites") databases.value = await api("/api/v1/admin/content-databases");
        if (["lists","libraries"].includes(type)) types.value = await api(root + "/columns");
        model.value = editing ? { editing, title:record.value.title, body:record.value.source ?? record.value.body,
          translations:JSON.stringify(record.value.localizedBodies ?? {},null,2) } : {
          title:"",slug:"",inheritPermissions:true,fields:[],contentDatabaseId:(databases.value.find(d => d.isDefault) || databases.value[0])?.id
        };
        if (selectedId) {
          const selected = templates.value.find(t => t.id === selectedId);
          if (!selected) throw new Error("Template unavailable for this destination.");
          Object.assign(model.value,{templateId:selected.id,includeContent:!!selected.includeContent,title:selected.name});
        }
        panel.value = type;
      });
    }
    function submit() {
      run(async () => {
        const m = model.value, type = panel.value;
        const slug = m.slug || slugify(m.title);
        let body = { title:m.title,slug };
        if (type === "sites") {
          const origins = split(m.origins);
          for (const origin of origins) {
            const parsed = new URL(origin);
            if (!["http:","https:"].includes(parsed.protocol) || parsed.origin !== origin)
              throw new Error("Enter each allowed origin without a path or trailing slash.");
          }
          body = { ...body, description:m.description,contentDatabaseId:m.contentDatabaseId,corsAllowedOriginsJson:JSON.stringify(origins) };
        }
        if (type === "subsites") body.inheritPermissions = m.inheritPermissions;
        if (["lists","libraries"].includes(type)) body = { name:m.title,slug,description:m.description,fields:schema(m.fields) };
        if (m.templateId) {
          delete body.fields;
          Object.assign(body,{templateId:m.templateId,includeContent:!!m.includeContent});
        }
        if (type === "pages") body = { ...body,body:m.body ?? "",localizedBodies:JSON.parse(m.translations || "{}") };
        if (type === "apps") body = { name:m.title,html:m.html,libraryId:m.libraryId };
        if (m.editing) {
          await api(address() + "?version=" + record.value.version,{method:"PUT",body});
          close();
          await load();
          return;
        }
        const result = await post(type === "sites" ? "/api/v1/sites" : root + "/" + type,body);
        close();
        if (type === "sites") state.navigation = await navigation();
        await router.push(result.path || tree.value.path + "/apps/" + result.id);
      });
    }
    function creator() {
      const type = panel.value, m = model.value;
      return form(submit,[
        h("h2",m.editing ? "Edit page" : "New " + names[type].toLowerCase()),
        templateKinds[type] && templatePicker(m,templates.value,type),
        grid(field(m,"title","Name",{required:true,maxlength:256,autofocus:true}),
          type !== "apps" && !m.editing && field(m,"slug","URL key",{pattern:"[a-z0-9]+(?:-[a-z0-9]+)*",maxlength:63,placeholder:slugify(m.title) || "my-project"})),
        type !== "apps" && !m.editing && h("code",{class:"copy"},(tree.value?.path || "") + "/" + type + "/" + (m.slug || slugify(m.title))),
        type === "sites" && grid(select(m,"contentDatabaseId","Content database",databases.value.map(d => [d.id,d.name])),
          field(m,"description","Description"),field(m,"origins","Allowed client origins",{placeholder:"https://app.example.org"})),
        type === "subsites" && check(m,"inheritPermissions","Inherit parent permissions"),
        ["lists","libraries"].includes(type) && field(m,"description","Description for users and the site assistant",{rows:3,maxlength:4000}),
        ["lists","libraries"].includes(type) && !m.templateId && columns(m.fields,types.value,tree.value),
        type === "apps" && (tree.value.libraries.some(l => l.canCreateApp)
          ? select(m,"libraryId","Application library",tree.value.libraries.filter(l => l.canCreateApp).map(l => [l.id,l.title]))
          : note("Create a library with draft access first, or open the site assistant to create one.")),
        type === "apps" && field(m,"html","Sandboxed HTML application",{rows:14,required:true}),
        type === "pages" && field(m,"body","Page content",{rows:12}),
        type === "pages" && h("details",[h("summary","Translations"),field(m,"translations","Page bodies by locale (JSON)",{rows:5,placeholder:'{"ar":"…"}'})]),
        alert(error.value),row(save(["apps","pages"].includes(type) ? "Save draft" : "Create",busy.value || type === "apps" && !m.libraryId),button("Cancel",() => close()))
      ]);
    }
    function showAssistant() {
      teardown?.();
      panel.value = "assistant";
    }
    function overview() {
      const t = tree.value;
      const allowed = { sites:state.navigation?.canCreateSite,subsites:can("ManageSite"),pages:can("Create"),
        lists:can("ManageList"),libraries:can("ManageList"),apps:can("ManageSite") };
      const sections = home ? ["sites"] : kinds;
      return [
        h("div",{class:"hero"},[
          h("div",[h("small",{class:"eyebrow"},home ? "Workspace" : t.subsiteId ? "Subsite" : "Site"),
            h("h1",home ? "My sites" : t.title),t?.description && h("p",t.description)]),
          row(t?.chatEnabled && providers.value.length > 0 && button("Site assistant",showAssistant,"primary"),
            !home && can("ManageSite") && button("Skills",() => panel.value = "skills"),
            !home && can("ManageSite") && button("Save as template",() => panel.value = "template"),
            !home && button("Scheduled jobs",() => panel.value = "jobs"),
            !home && button("Connectors",() => panel.value = "connectors"),
            !home && can("ManageSite") && button("Configure connectors",() => panel.value = "connectorAdmin"),
            !home && !t.subsiteId && can("ManageSite") && button("Settings",() => { model.value = {title:t.title,description:t.description || ""}; panel.value = "siteSettings"; }),
            can("ManagePermissions") && button("Permissions",() => panel.value = "access"))
        ]),
        row(...sections.filter(k => allowed[k]).map(k => button("+ " + names[k],() => open(k),"primary",busy.value))),
        ...sections.map(k => {
          const items = home ? state.navigation.sites : t[k];
          return items.length ? h("section",{class:"block"},[h("h2",[plural[k],h("small",String(items.length))]),cards(items,k)]) : null;
        }),
        !sections.some(k => (home ? state.navigation.sites : t[k]).length) &&
          h("div",{class:"card empty"},home ? "No sites are available yet." : "There is no content here yet.")
      ];
    }
    function documentView() {
      const page = kind === "pages", v = record.value;
      const draft = page ? !v.published : preview.value;
      const library = !page && tree.value.libraries.find(l => l.id === v.libraryId);
      const allowed = action => page ? v.permissions.includes(action) : can("ManageSite");
      return [
        h("div",{class:"hero"},[h("h1",v.title || v.name),h("span",{class:draft ? "draft" : "status"},draft ? "Draft" : "Published")]),
        row(page && allowed("Edit") && button("Edit",() => open("pages",true)),
          !page && tree.value.chatEnabled && providers.value.length && entry().canEditApp ? button("Edit with assistant",showAssistant) : null,
          !page && entry().status === "Published" && entry().hasDraft && link(entry().path + (draft ? "" : "?preview=true"),draft ? "View published" : "Review draft","button"),
          library && link(library.path,"Open " + library.title,"button"),
          draft && allowed("ApprovePublish") && button("Publish",() => run(async () => {
            await post(address() + "/publish" + (page ? "?version=" + v.version : "?revision=" + v.revision),{});
            if (!page && route.query.preview) return router.replace(entry().path);
            await load();
          }),"primary",busy.value),
          page && allowed("ManagePermissions") && button("Permissions",() => panel.value = "access"),
          !page && allowed("ManageSite") && h("a",{class:"button",href:address()+"/mockup"},"Export offline mockup")),
        library && row(...v.files.filter(f => f.name.endsWith(".md")).map(f =>
          h("a",{href:library.path + "/app-" + entry().id.replaceAll("-","") + "/" + f.name + (draft ? "?preview=true" : ""),
            target:"_blank",rel:"noopener"},f.name)),h("span",{class:"muted"},"Revision " + v.revision)),
        page ? h("article",{class:"page-body card"},v.body) : h("div",{class:"app-host",ref:frame})
      ];
    }
    return () => h("section",{class:"workspace"},[
      !home && h("nav",{class:"crumbs","aria-label":"Breadcrumb"},[link("/","Sites"),
        ...(tree.value?.breadcrumbs || []).map(c => link(c.path,c.title)),kind && h("span",entry()?.title)]),
      !panel.value && alert(error.value),
      !ready.value && !error.value && note("Loading workspace…"),
      ready.value && (panel.value === "access" ? h(Access,{tree:tree.value,url:address(),close}) :
        panel.value === "jobs" ? h(Jobs,{tree:tree.value,providers:providers.value,close:() => close(false)}) :
        panel.value === "connectors" ? h(ConnectorRunner,{tree:tree.value,close:() => close(false)}) :
        panel.value === "connectorAdmin" ? h(Connectors,{scopeUrl:tree.value.apiUrl,scopeTitle:tree.value.title,
          close:() => close(false)}) :
        panel.value === "siteSettings" ? form(() => run(async () => {
          await api(tree.value.apiUrl,{method:"PUT",body:{title:model.value.title,description:model.value.description}});
          panel.value = ""; await load();
        }),[h("h2","Site settings"),field(model.value,"title","Name",{required:true,maxlength:256}),
          field(model.value,"description","Description",{rows:3,maxlength:4000}),alert(error.value),
          row(save("Save",busy.value),button("Cancel",() => close()))]) :
        panel.value === "template" ? h(SaveTemplate,{url:tree.value.apiUrl,name:tree.value.title,kind:"Site",close:() => close()}) :
        panel.value === "skills" ? h(Skills,{tree:tree.value,close:() => close()}) :
        panel.value === "assistant" ? h(Assistant,{tree:tree.value,providers:providers.value,app:kind === "apps" ? entry() : null,
          close:() => close(true),saved:() => close(true)}) : panel.value ? creator() : !kind ? overview() :
        ["lists","libraries"].includes(kind) ? h(Collection,{tree:tree.value,item:entry(),itemId:parts[end+3]}) : documentView()),
      ready.value && !home && !panel.value && h("footer",{class:"api-link"},[
        h("span","REST API"),h("code",address()),button("Copy URL",() => run(async () => {
          await copy(location.origin + address()); message.value = "Copied";
        }),"quiet"),message.value])
    ]);
  }
};
