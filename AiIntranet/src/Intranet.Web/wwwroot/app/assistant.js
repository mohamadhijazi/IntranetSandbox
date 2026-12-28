import { h, ref, onMounted } from "vue";
import { useRouter } from "vue-router";
import { api } from "./api.js";
import { alert, button, field, form, grid, note, row, select } from "./ui.js";

export const Assistant = {
  props:["tree","providers","app","close","saved"],
  setup(props) {
    const root = props.tree.apiUrl, router = useRouter();
    const models = props.providers;
    const options = props.tree.apps.filter(a => a.canEditApp);
    const destinations = ref(props.tree.libraries.filter(l => l.canCreateApp));
    const skills = ref([]), busy = ref(false), error = ref(""), messages = ref([]), proposal = ref();
    const m = ref({
      provider:models[0].id, model:models[0].models[0], prompt:"", build:!!props.app,
      appId:props.app?.id || "new", name:"", libraryId:destinations.value[0]?.id
    });
    const selected = () => options.find(a => a.id === m.value.appId);
    const canBuild = props.tree.permissions.includes("ViewDraftPreview") &&
      (props.tree.permissions.includes("Create") || options.length);
    async function work(action) {
      if (busy.value) return;
      busy.value = true;
      error.value = "";
      try { await action(); } catch(e) { error.value = e.message; }
      finally { busy.value = false; }
    }
    onMounted(() => work(async () => skills.value = await api(root + "/skills")));
    function reset() {
      messages.value = [];
      proposal.value = null;
      error.value = "";
    }
    function createLibrary() {
      work(async () => {
        const library = await api(root + "/libraries",{method:"POST",body:{name:"Applications",
          slug:"applications",description:"Site applications and their Markdown documentation."}});
        destinations.value.push(library);
        m.value.libraryId = library.id;
      });
    }
    function send() {
      const input = m.value, app = selected();
      if (!input.prompt.trim() || proposal.value) return;
      work(async () => {
        const conversation = [...messages.value,{role:"user",content:input.prompt.trim()}].slice(-19);
        const body = {provider:input.provider,model:input.model,messages:conversation,build:input.build};
        if (input.build) Object.assign(body,{appId:app?.id,name:app?.title || input.name.trim(),libraryId:app?.libraryId || input.libraryId});
        const response = await api(root + "/ai/chat",{method:"POST",body});
        if (input.build) proposal.value = {...response.proposal,revision:response.revision,name:body.name,
          libraryId:body.libraryId,appId:body.appId};
        messages.value = [...conversation,{role:"assistant",content:response.reply.slice(0,16000)}];
        input.prompt = "";
      });
    }
    function provision(change) {
      work(async () => {
        const fields = (change.fields || []).map(({internalName,type,label,isRequired,choices}) => ({
          internalName,type,label,isRequired,allowedChoicesJson:JSON.stringify(choices || [])
        }));
        if (change.action === "addColumns") {
          const target = props.tree.lists.find(l => l.slug === change.slug);
          if (!target) throw new Error("List unavailable in this workspace.");
          const current = await api(target.apiUrl);
          await api(target.apiUrl,{method:"PUT",body:{name:current.name,schemaVersion:current.schemaVersion,
            fields:[...current.fields,...fields]}});
        } else {
          const path = change.action === "createList" ? "/lists" : "/libraries";
          await api(root + path,{method:"POST",body:{name:change.name,slug:change.slug,description:change.description,fields}});
        }
        change.applied = true;
      });
    }
    function persist() {
      work(async () => {
        const p = proposal.value;
        const {name,libraryId,revision,html,summary,reference} = p;
        const result = await api(root + "/apps" + (p.appId ? "/" + p.appId : ""),{
          method:p.appId ? "PUT" : "POST",body:{name,libraryId,revision,html,summary,reference}});
        const path = result.path + "?preview=true";
        if (router.currentRoute.value.fullPath === path) props.saved();
        else await router.push(path);
      });
    }
    return () => {
      const input = m.value, app = selected(), p = proposal.value;
      const provider = models.find(o => o.id === input.provider);
      return form(send,[
        row(h("h2","Site assistant"),h("small",props.tree.title)),
        !p && h("fieldset",{class:"assistant-input",disabled:busy.value},[
          row(button("Ask a question",() => { input.build = false; reset(); },!input.build ? "active" : ""),
            canBuild && button("Build an app",() => { input.build = true; reset(); },input.build ? "active" : "")),
          grid(select(input,"provider","Provider",models.map(o => [o.id,o.id]),id => {
            input.model = models.find(o => o.id === id).models[0]; reset();
          }),select(input,"model","Model",provider.models.map(id => [id,id]),reset)),
          input.build && grid(select(input,"appId","Application",[["new","Create a new application"],...options.map(a => [a.id,"Edit " + a.title])],reset),
            !app && field(input,"name","Application name",{required:true,maxlength:160,placeholder:"Purchase requests"}),
            !app && destinations.value.length > 0 && select(input,"libraryId","Save in library",destinations.value.map(l => [l.id,l.title]))),
          input.build && !app && !destinations.value.length && h("div",[
            note("A library with create, edit and draft access is needed to store the application and its documentation."),
            props.tree.permissions.includes("ManageList") && button("Create Applications library",createLibrary)
          ])
        ]),
        h("details",[h("summary","Site context and active skills (" + skills.value.length + ")"),
          h("a",{href:root + "/ai/info.md",target:"_blank",rel:"noopener"},"Open current site info.md"),
          ...skills.value.map(skill => h("details",[
            h("summary",skill.scope + " · " + skill.fileName),h("pre",{class:"page-body"},skill.publishedMarkdown)
          ]))]),
        note("The selected provider receives your messages, approved instructions, accessible schemas and connector operations. Editing also sends the current app source and Markdown. Keep secrets out of these files."),
        ...messages.value.map(msg => h("section",{class:"assistant-message " + msg.role},[
          h("strong",msg.role === "user" ? "You" : "Assistant"),h("p",{class:"page-body"},msg.content)
        ])),
        p ? h("section",{class:"column"},[
          h("h3","Review " + p.name),
          h("details",[h("summary","index.html"),h("pre",{class:"assistant-code"},p.html)]),
          h("details",[h("summary","reference.md"),h("pre",{class:"page-body"},p.reference)]),
          p.resources?.length > 0 && note("Review each proposed change. Applying a change updates this workspace immediately and persists even if you discard the app."),
          ...(p.resources || []).map(change => h("section",{class:"column"},[
            h("strong",({createList:"Create list",createLibrary:"Create library",addColumns:"Add list columns"})[change.action] + " · " + change.slug),
            h("pre",{class:"page-body"},JSON.stringify(change,null,2)),
            change.applied ? note("Applied") : row(button("Apply this change",() => provision(change),"",busy.value))
          ])),
          note("Saving creates draft versions of index.html, info.md and reference.md. A site manager reviews and publishes the app."),
          row(button("Save draft and preview",persist,"primary",busy.value || p.resources?.some(c => !c.applied)),button("Discard proposal",() => {
            proposal.value = null;
            input.prompt = messages.value.at(-2).content;
            messages.value = messages.value.slice(0,-2);
          },"",busy.value))
        ]) : field(input,"prompt",input.build ? "What should the app do?" : "Your question",{rows:4,required:true,maxlength:16000,disabled:busy.value,
          placeholder:input.build ? "Show requests by status, let staff submit a new request and schedule a weekly reminder." : "Which lists could support an approval workflow?"}),
        alert(error.value),
        row(!p && h("button",{type:"submit",class:"button primary",disabled:busy.value || !input.prompt.trim() ||
          (input.build && !app && !input.libraryId)},busy.value ? "Working…" : input.build ? "Generate draft" : "Send"),
          button("Close",props.close,"",busy.value))
      ]);
    };
  }
};
