import { h, ref, onMounted } from "vue";
import { useRoute, useRouter } from "vue-router";
import { api, navigation } from "./api.js";
import { alert, button, check, control, field, form, grid, link, note, row, save, select } from "./ui.js";

const root = "/api/v1/templates";
export const templateKinds = {sites:"Site",subsites:"Site",lists:"List",libraries:"Library"};
const labels = {Site:"Sites",List:"Lists",Library:"Libraries"};
const source = t => t.starter ? "Starter" : !t.approved ? "Awaiting approval" : t.shared ? "Organization" : "Private";
const destination = t => "/templates/" + t.id;
export const availableTemplates = async type => (await api(root)).filter(t => t.canUse && t.kind === templateKinds[type]);

function preview(t) {
  return !!t.preview?.length && h("details",{class:"template-preview"},[
    h("summary","Preview structure"),
    ...t.preview.map(c => h("section",[
      h("strong",c.kind + " · " + c.name),
      note(c.columns.length ? c.columns.join(" · ") : "Standard file properties")
    ]))
  ]);
}

export function templatePicker(model, options, type) {
  const selected = options.find(t => t.id === model.templateId);
  return h("section",{class:"template-picker"},[
    control("Start from",h("select",{value:model.templateId || "",onChange:e => {
      model.templateId = e.target.value;
      model.includeContent = !!options.find(t => t.id === model.templateId)?.includeContent;
    }},[
      h("option",{value:""},"Blank " + (type === "subsites" ? "subsite" : templateKinds[type].toLowerCase())),
      ...["Private","Organization","Starter"].map(group => {
        const items = options.filter(t => source(t) === group);
        return items.length ? h("optgroup",{label:group},items.map(t => h("option",{value:t.id},
          t.name + (t.includeContent ? " · with content" : "")))) : null;
      })
    ])),
    selected && h("div",{class:"column"},[
      selected.description && h("p",selected.description),note(selected.summary),preview(selected),
      selected.includeContent && check(model,"includeContent","Copy published content from this template"),
      note("The copy uses the destination's permissions. You can change its settings after creation.")
    ])
  ]);
}

export const SaveTemplate = {
  props:["url","name","kind","close"],
  setup(props) {
    const m = ref({name:props.name,description:"",includeContent:false,shared:false});
    const busy = ref(false), result = ref(), error = ref("");
    async function submit() {
      if (busy.value) return;
      error.value = "";
      busy.value = true;
      try { result.value = await api(props.url + "/templates",{method:"POST",body:m.value}); }
      catch(e) { error.value = e.message; }
      finally { busy.value = false; }
    }
    const details = {
      Site:["Subsites, collection schemas, views, folders and published skills","Published pages, records, files and library-hosted apps. Copied apps and skills require review."],
      List:["Columns, validation rules and saved views","Published records and their translations."],
      Library:["Metadata columns and the folder structure","Published documents, file contents and metadata."]
    }[props.kind];
    return () => result.value ? h("section",{class:"card editor"},[
      h("h2","Template saved"),h("strong",result.value.name),note(result.value.summary),
      note(result.value.approved ? "Ready to use in the creation form." : "Waiting for a global administrator to review the template."),
      row(link(destination(result.value),"View template","button primary"),button("Done",props.close))
    ]) : form(submit,[
      h("h2","Save " + props.kind.toLowerCase() + " as a template"),
      field(m.value,"name","Template name",{required:true,maxlength:256,autofocus:true}),
      field(m.value,"description","When should someone use this template?",{rows:3,maxlength:2000}),
      note(details[0] + " are included."),
      check(m.value,"includeContent","Include published content"),
      m.value.includeContent && note(details[1] + " Only readable published versions are copied. Drafts and version history stay here."),
      check(m.value,"shared","Share with everyone in the organization after administrator approval"),
      m.value.shared ? note("Anyone with creation rights can copy this template and its included data. Review sensitive content before sharing.") :
        note("Private templates are available to you and global administrators."),
      note("Copies use destination permissions. Accounts, credentials, connections and scheduled jobs are excluded."),
      alert(error.value),row(save("Save template",busy.value),button("Cancel",props.close,"",busy.value))
    ]);
  }
};

export const TemplatesView = {
  setup() {
    const route = useRoute(), router = useRouter(), items = ref([]), nav = ref(), target = ref();
    const filter = ref({kind:"All",text:"",site:"",source:"All"}), error = ref(""), busy = ref(false);
    const selected = () => items.value.find(t => t.id === route.params.templateId);
    async function work(task) {
      if (busy.value) return;
      error.value = ""; busy.value = true;
      try { await task(); } catch(e) { error.value = e.message; }
      finally { busy.value = false; }
    }
    async function load() {
      items.value = await api(root);
      nav.value = await navigation();
    }
    onMounted(() => work(load));
    function choose(path) {
      work(async () => {
        target.value = null;
        if (path) target.value = await api("/api/v1" + path + "/tree");
      });
    }
    function approve(t) {
      if (!window.confirm("Approve “" + t.name + "” for " + (t.shared ? "the entire organization" : "its owner") +
        (t.includeContent ? " including its saved content?" : "?"))) return;
      work(async () => { await api(root + "/" + t.id + "/approve",{method:"POST"}); await load(); });
    }
    function start(t,path,create) {
      router.push({path,query:{create,templateId:t.id}});
    }
    function useTemplate(t) {
      const site = target.value;
      const kind = t.kind === "Site" ? "subsites" : t.kind === "List" ? "lists" : "libraries";
      const allowed = site?.permissions.includes(t.kind === "Site" ? "ManageSite" : "ManageList");
      return h("section",{class:"column"},[
        h("h2","Choose a destination"),
        t.kind === "Site" && nav.value?.canCreateSite && row(button("Create a top-level site",() => start(t,"/","sites"),"primary")),
        select(filter.value,"site",t.kind === "Site" ? "Create a subsite under" : "Choose a site",
          (nav.value?.sites || []).map(s => [s.path,s.title]),choose,false),
        site && h("nav",{class:"crumbs"},site.breadcrumbs.map(c => button(c.title,() => choose(c.path),"quiet",busy.value))),
        site?.subsites.length > 0 && row(...site.subsites.map(s => button("↳ " + s.title,() => choose(s.path),"",busy.value))),
        site && (allowed ? row(button("Create " + (kind === "subsites" ? "subsite" : t.kind.toLowerCase()) + " in " + site.title,
          () => start(t,site.path,kind),"primary",busy.value)) : note("Choose a location where you have creation rights."))
      ]);
    }
    function detail(t) {
      return h("article",{class:"card editor"},[
        row(link("/templates","← Templates"),h("small",t.kind + " · " + source(t))),
        h("h1",t.name),t.description && h("p",t.description),note(t.summary),preview(t),
        note(t.includeContent ? "Includes published content. Choose whether to copy it when creating your " + t.kind.toLowerCase() + "." : "Structure only"),
        row(t.canDownload && h("a",{class:"button",href:root + "/" + t.id + "/download"},"Download package"),
          t.canApprove && button("Approve template",() => approve(t),"primary",busy.value)),
        t.canUse ? useTemplate(t) : note("A global administrator must approve this template before use.")
      ]);
    }
    return () => {
      const f = filter.value, active = selected();
      const visible = items.value.filter(t => (f.kind === "All" || t.kind === f.kind) &&
        (f.source === "All" || (f.source === "Mine" ? t.mine : source(t) === f.source)) &&
        [t.name,t.description,t.summary].join(" ").toLowerCase().includes(f.text.trim().toLowerCase()));
      return h("section",{class:"workspace"},[
        alert(error.value),busy.value && note("Loading templates…"),
        route.params.templateId ? active ? detail(active) : !busy.value && link("/templates","Template unavailable. Return to templates.") :
        h("div",{class:"column"},[
          h("h1","Templates"),note("Start from a ready-made structure or a saved copy. Use Save as template on any site, list or library you manage."),
          row(...["All","Site","List","Library"].map(k => button(labels[k] || "All templates",() => f.kind = k,f.kind === k ? "active" : ""))),
          grid(field(f,"text","Search templates",{type:"search",placeholder:"Search by name or purpose"}),
            select(f,"source","Show",["All","Mine","Starter","Organization","Awaiting approval"].map(v => [v,v]))),
          h("div",{class:"template-grid"},visible.map(t => link(destination(t),[
            row(h("small",{class:"eyebrow"},t.kind),h("span",{class:t.approved ? "status" : "draft"},source(t))),
            h("h2",t.name),t.description && h("p",t.description),note(t.summary),
            h("strong",t.canUse ? "Use template →" : "Review template →")
          ],"card template-card"))),
          !visible.length && !busy.value && note("No matching templates.")
        ])
      ]);
    };
  }
};
