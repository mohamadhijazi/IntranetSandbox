import { DocumentUpload } from "./document-upload.js";
import { h, ref, onMounted } from "vue";
import { api, uploadFile } from "./api.js";
import { button, check, control, form, link, note, alert, row, grid, table, save } from "./ui.js";
import { columns, schema as columnSchema, display, editValues, editor, label, optionsFor, serialize } from "./columns.js";
import { Access } from "./access.js";
import { SaveTemplate } from "./template-catalog.js";

const Explorer = {
  props: ["tree","item","canWrite","close"],
  setup(props) {
    const mount = "/webdav" + props.item.path;
    const webDavUrl = location.origin + mount + "/";
    const share = "\\\\" + location.hostname + "@SSL" + (location.port ? "@" + location.port : "") +
      "\\DavWWWRoot" + mount.replaceAll("/","\\");
    const mapCommand = `net use Z: "${share}" * /user:YOUR_USERNAME /persistent:no`;
    const enabled = location.protocol === "https:";
    const user = ref(), token = ref(""), busy = ref(false), message = ref(""), error = ref("");
    const config = ref({write:props.canWrite});
    onMounted(async () => {
      try { user.value = await api("/api/v1/auth/me"); } catch(e) { error.value = e.message; }
    });
    const copy = async value => {
      try { await navigator.clipboard.writeText(value); message.value = "Copied to clipboard."; }
      catch { error.value = "Select the value and copy it manually."; }
    };
    const issue = async () => {
      busy.value = true;
      error.value = "";
      try {
        const result = await api("/api/v1/auth/pats",{method:"POST",body:{
          scopes:[config.value.write ? "WebDAV:ReadWrite" : "WebDAV:Read"],siteId:props.tree.siteId,
          expiresUtc:new Date(Date.now()+30*86400000).toISOString()
        }});
        token.value = result.token;
      } catch(e) { error.value = e.message; }
      finally { busy.value = false; }
    };
    return () => h("section",{class:"card editor"},[
      h("h2","Open in File Explorer"),
      !enabled && alert("Connect to this intranet over HTTPS to use WebDAV."),
      note("Start the Windows WebClient service, then paste the complete path below in the File Explorer address bar. Keep the \\webdav segment."),
      h("code",{class:"copy"},share),
      row(button("Copy Explorer path",() => copy(share),"primary",!enabled),button("Copy WebDAV URL",() => copy(webDavUrl),"",!enabled)),
      note("If Explorer reuses old credentials, run this in PowerShell. Replace YOUR_USERNAME with your sign-in name and enter the site token when prompted."),
      h("code",{class:"copy"},mapCommand),button("Copy mapping command",() => copy(mapCommand),"",!enabled),
      location.hostname === "localhost" && note("For local development, Windows must trust the HTTPS development certificate. Run dotnet dev-certs https --trust in PowerShell if Explorer cannot find the path."),
      h("p",["Sign in as ",h("strong",user.value?.name)," with a site access token as the password."]),
      note("The token lasts 30 days and follows your permissions on this site. Revoke it from your profile. Uploads and file moves create drafts. Required metadata must have defaults for new Explorer uploads."),
      !token.value && props.canWrite && check(config.value,"write","Allow changes through WebDAV"),
      token.value ? h("div",[
        h("strong","Save this token now. It is shown only once."),
        h("code",{class:"copy"},token.value),button("Copy token",() => copy(token.value))
      ]) : button("Create site token",issue,"",!enabled || busy.value),
      alert(error.value),row(button("Close",props.close),h("span",{role:"status"},message.value))
    ]);
  }
};

export const Collection = {
  props: ["item","tree","itemId"],
  setup(props) {
    const base = props.item.apiUrl, files = props.item.type === "library";
    const schema = ref(), all = ref([]), folders = ref([]), folder = ref(""), newFolder = ref(""), options = ref({}), values = ref({}), current = ref(), panel = ref("");
    const progress = ref(0), file = ref(), busy = ref(false), error = ref(""), preview = ref(false), page = ref(0);
    const query = ref(""), sort = ref(""), direction = ref(1), limit = 50;
    const settings = ref({ name:"" });
    function openSettings() {
      run(async () => {
        const types = files ? null : await api(props.tree.apiUrl + "/columns");
        settings.value = {
          name:schema.value.name, description:schema.value.description || "", types,
          fields:schema.value.fields.map(f => ({...f, choices:["Choice","MultiChoice"].includes(f.type)
            ? JSON.parse(f.allowedChoicesJson).join("\n") : undefined}))
        };
        panel.value = "settings";
      });
    }
    const can = action => schema.value?.permissions.includes(action);
    const address = id => base + "/items" + (id ? "/" + id : "");
    const status = item => item.status || item.publishStatus;
    async function run(task) {
      if (busy.value) return;
      busy.value = true;
      error.value = "";
      try { await task(); } catch (e) { error.value = e.message; }
      finally { busy.value = false; }
    }
    async function load() {
      const folderQuery = files && !props.itemId ? "&path=" + encodeURIComponent("/" + folder.value) : "";
      const request = address(props.itemId) + "?preview=" + preview.value + "&take=" + limit + "&skip=" + page.value * limit + folderQuery;
      const result = await api(request);
      all.value = props.itemId ? [{...result,id:result.id || result.headerId}] : result;
      if (files && !props.itemId) folders.value = await api(base + "/folders");
    }
    onMounted(() => run(async () => {
      schema.value = await api(base);
      preview.value = can("ViewDraftPreview");
      await load();
    }));
    function close(reload) {
      panel.value = "";
      error.value = "";
      current.value = file.value = null;
      if (reload) run(load);
    }
    function edit(item) {
      run(async () => {
        current.value = item;
        progress.value = 0;
        options.value = await optionsFor(schema.value.fields,props.tree);
        values.value = editValues(schema.value.fields,item?.fields);
        panel.value = files && !item ? "upload" : "editor";
      });
    }
    function submit() {
      run(async () => {
        const fields = serialize(schema.value.fields,values.value);
        const method = current.value ? "PUT" : "POST", url = address(current.value?.id);
        if (files) await uploadFile(url,file.value,value => progress.value = value,fields,method,"/" + folder.value);
        else await api(url,{method,body:{fieldValues:fields}});
        close();
        preview.value = can("ViewDraftPreview");
        page.value = 0;
        await load();
      });
    }
    function mutate(item, action) {
      if (action === "delete" && !confirm("Remove " + item.fileName + " from this library?")) return;
      run(async () => {
        if (action === "delete") await api(address(item.id),{method:"DELETE"});
        else await api(address(item.id) + "/" + action,{method:"POST",body:{}});
        if (props.itemId && action === "delete") location.assign(props.item.path);
        else await load();
      });
    }
    function permissions(item) { current.value = item; panel.value = "access"; }
    function editForm() {
      return form(submit,[
        h("h2",files ? "Upload a new version" : current.value ? "Edit item" : "New item"),
        files && control("Document",h("input",{type:"file",required:true,onChange:e => file.value = e.target.files[0]})),
        grid(...schema.value.fields.map(f => editor(f,values.value,options.value))),
        files && busy.value && h("progress",{value:progress.value,max:100}),
        note("Saving a draft keeps the published version available to readers."),
        alert(error.value),row(save("Save draft",busy.value),button("Cancel",() => close(),"",busy.value))
      ]);
    }
    function actions(item) {
      const draft = status(item) === "Draft";
      const app = files && ["index.html","info.md","reference.md"].includes(item.fileName) && props.tree.apps.find(a =>
        a.libraryId === props.item.id && item.folderPath === "/app-" + a.id.replaceAll("-",""));
      return row(
        files && h("a",{class:"button",href:address(item.id) + "/download?preview=" + preview.value},"Download"),
        app && link(app.path + (draft && app.hasDraft ? "?preview=true" : ""),draft && app.hasDraft ? "Review app draft" : "Open app","button"),
        !app && can("Edit") && preview.value && button(files ? "Replace" : "Edit",() => edit(item),"quiet"),
        !files && draft && can("Edit") && button("Request review",() => mutate(item,"review"),"quiet",busy.value),
        !app && can("ApprovePublish") && ["Draft","InReview"].includes(status(item)) && button("Publish",() => mutate(item,"publish"),"primary",busy.value),
        can("ManagePermissions") && button("Permissions",() => permissions(item),"quiet"),
        files && can("Delete") && button("Remove",() => mutate(item,"delete"),"danger",busy.value));
    }
    function createFolder() {
      run(async () => {
        const name = newFolder.value.trim().replace(/^\/+|\/+$/g, "");
        if (!name) return;
        const target = folder.value ? folder.value + "/" + name : name;
        await api(base + "/folders", { method: "POST", body: { path: target } });
        newFolder.value = "";
        panel.value = "";
        await load();
      });
    }
    function deleteFolder(target) {
      if (!confirm("Delete folder " + target + "?")) return;
      run(async () => {
        await api(base + "/folders?path=" + encodeURIComponent(target), { method: "DELETE" });
        await load();
      });
    }
    function openFolder(target) {
      folder.value = target;
      page.value = 0;
      run(load);
    }
    function folderForm() {
      return form(createFolder, [
        h("h2", "New folder" + (folder.value ? " in /" + folder.value : "")),
        control("Folder name", h("input", { type: "text", required: true, placeholder: "e.g. Policies", value: newFolder.value, onInput: e => newFolder.value = e.target.value })),
        note("Folders are stored virtually in the database and appear immediately in both the browser and WebDAV Explorer."),
        alert(error.value), row(save("Create folder", busy.value), button("Cancel", () => close(), "", busy.value))
      ]);
    }
    function changePage(amount) {
      page.value += amount;
      run(load);
    }
    function content() {
      const fields = schema.value.fields;
      const key = f => f.internalName;
      const value = (v,k) => display((v.display || v.fields)?.[k]);
      const parentOf = p => { const i = p.lastIndexOf("/"); return i >= 0 ? p.slice(0, i) : ""; };
      const childFolders = files && !props.itemId ? folders.value.filter(f => parentOf(f) === folder.value && f.toLowerCase().includes(query.value.toLowerCase())) : [];
      const rows = all.value.filter(v => JSON.stringify([v.fields,v.fileName,v.folderPath]).toLowerCase().includes(query.value.toLowerCase()));
      if (sort.value) rows.sort((a,b) => direction.value * value(a,sort.value).localeCompare(value(b,sort.value),undefined,{numeric:true}));
      const crumbs = folder.value ? folder.value.split("/") : [];
      return [
        files && !props.itemId && row(
          button(props.item.title, () => openFolder(""), folder.value ? "quiet" : "active"),
          ...crumbs.map((seg, i) => button(" / " + seg, () => openFolder(crumbs.slice(0, i + 1).join("/")), i === crumbs.length - 1 ? "active" : "quiet"))),
        row(h("input",{type:"search","aria-label":"Filter rows",placeholder:"Filter this page",value:query.value,onInput:e => query.value = e.target.value}),
          fields.length > 0 && h("select",{"aria-label":"Sort by",value:sort.value,onChange:e => sort.value = e.target.value},[
            h("option",{value:""},"Default order"), ...fields.map(f => h("option",{value:key(f)},label(f)))]),
          sort.value && button(direction.value === 1 ? "Ascending" : "Descending",() => direction.value *= -1),
          can("ViewDraftPreview") && button(preview.value ? "Show published" : "Include drafts",() => {
            preview.value = !preview.value; page.value = 0; run(load);
          },"",busy.value)),
        (childFolders.length || rows.length) ? table([...(files ? ["Document","Size"] : []),...fields.map(label),"Version","Actions"],[
          ...childFolders.map(f => [
            button("📁 " + f.split("/").pop(), () => openFolder(f), "quiet"),
            "Folder", ...fields.map(() => "—"), "—",
            can("Delete") ? button("Remove", () => deleteFolder(f), "danger", busy.value) : "—"
          ]),
          ...rows.map(item => {
            const url = props.item.path + "/items/" + item.id;
            const fileUrl = files ? props.item.path + "/" +
              [...(item.folderPath === "/" ? [] : item.folderPath.split("/").filter(Boolean)), item.fileName]
                .map(encodeURIComponent).join("/") + (preview.value ? "?preview=true" : "") : url;
            return [
              ...(files ? [h("a",{href:fileUrl,target:"_blank",rel:"noopener"},item.fileName),
                new Intl.NumberFormat(undefined,{maximumFractionDigits:1}).format(item.sizeBytes / 1024) + " KB"] : []),
              ...fields.map((f,i) => !files && i === 0 ? link(url,value(item,key(f))) : value(item,key(f))),
              h("span",{class:status(item) === "Published" ? "status" : "draft"},item.majorVersion + "." + item.minorVersion + " · " + status(item)),
              actions(item)
            ];
          })]) : !busy.value && h("div",{class:"empty card"},query.value ? "No matching records." : "No items in this view."),
        !props.itemId && (page.value > 0 || all.value.length === limit) && row(
          button("Previous",() => changePage(-1),"",busy.value || !page.value),"Page " + (page.value + 1),
          button("Next",() => changePage(1),"",busy.value || all.value.length < limit))
      ];
    }
    return () => {
      if (!schema.value) return alert(error.value) || note("Loading collection…");
      if (panel.value === "upload") return h(DocumentUpload, {
        url:base + "/uploads", folder:"/" + folder.value, fields:schema.value.fields, options:options.value,
        close:changed => {
          if (changed) { preview.value = can("ViewDraftPreview"); page.value = 0; query.value = ""; }
          close(changed);
        }
      });
      if (panel.value === "editor") return editForm();
      if (panel.value === "template") return h(SaveTemplate,{url:base,name:schema.value.name,kind:files ? "Library" : "List",close:() => close()});
      if (panel.value === "folder") return folderForm();
      if (panel.value === "settings") return form(() => run(async () => {
        const body = {name:settings.value.name,description:settings.value.description};
        if (!files) {
          const removed = schema.value.fields.filter(f => !settings.value.fields.some(c => c.id === f.id));
          if (removed.length && !window.confirm("Remove these columns and their stored SQL values? Historical versions will be retained.\n\n" +
              removed.map(label).join("\n"))) return;
          body.fields = columnSchema(settings.value.fields);
          body.schemaVersion = schema.value.schemaVersion;
        }
        await api(base,{method:"PUT",body});
        schema.value = await api(base);
        sort.value = "";
        panel.value = "";
        await load();
      }),[
        h("h2",files ? "Library settings" : "List settings"),
        control("Name",h("input",{value:settings.value.name,required:true,maxlength:256,onInput:e => settings.value.name = e.target.value})),
        control("Description for users and the site assistant",h("textarea",{value:settings.value.description,rows:3,maxlength:4000,onInput:e => settings.value.description = e.target.value})),
        !files && note("Edit display labels and rules here. Existing API keys and types stay fixed to preserve item data."),
        !files && columns(settings.value.fields,settings.value.types,props.tree,true),
        alert(error.value),row(save("Save",busy.value),button("Cancel",() => close()))
      ]);
      if (panel.value === "access") return h(Access,{tree:props.tree,url:current.value ? address(current.value.id) : base,close});
      if (panel.value === "explorer") return h(Explorer,{tree:props.tree,item:props.item,canWrite:can("Create") || can("Edit"),close:() => close()});
      return h("section",[
        h("div",{class:"hero"},[h("div",[h("small",{class:"eyebrow"},files ? "Document library" : "List"),h("h1",schema.value.name)]),
          row(props.itemId ? link(props.item.path,"All items","button") : can("Create") && button(files ? "Upload documents" : "+ New item",() => edit(),"primary",busy.value),
            files && !props.itemId && can("Create") && button("+ New folder",() => { newFolder.value = ""; error.value = ""; panel.value = "folder"; }),
            files && button("Open in File Explorer",() => panel.value = "explorer"),
            can("ManageList") && button("Settings",openSettings,"",busy.value),
            can("ManageList") && !props.itemId && button("Save as template",() => panel.value = "template","",busy.value),
            can("ManagePermissions") && button("Permissions",() => permissions()))]),
        h("details",{class:"schema"},[h("summary","Column settings · " + schema.value.fields.length),
          table(["Column","API key","Type","Required","Default"],schema.value.fields.map(f => [label(f),f.internalName,f.type,f.isRequired ? "Yes" : "No",f.defaultValue || "—"]))]),
        alert(error.value),busy.value && note("Updating…"),...content()
      ]);
    };
  }
};
