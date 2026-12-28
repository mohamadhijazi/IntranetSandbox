import { h, ref, onMounted } from "vue";
import { api } from "./api.js";
import { field, grid, select, button, row, save, alert, note, form, table } from "./ui.js";

export const Skills = {
  props:["admin","tree","close"],
  setup(props) {
    const base = (props.admin ? "/api/v1/admin" : props.tree.apiUrl) + "/skills";
    const items = ref([]), active = ref([]), model = ref(), review = ref(), error = ref(""), busy = ref(false), message = ref("");
    const local = skill => !props.admin || skill.scope === "Global";
    async function work(task) {
      if (busy.value) return;
      busy.value = true;
      message.value = error.value = "";
      try { await task(); } catch(e) { error.value = e.message; }
      finally { busy.value = false; }
    }
    async function load() {
      items.value = (await api(base + (props.admin ? "" : "/manage"))).sort((a,b) =>
        Number(a.skill.status === "Published") - Number(b.skill.status === "Published") ||
        a.location.localeCompare(b.location) || a.skill.fileName.localeCompare(b.skill.fileName));
      if (!props.admin) active.value = await api(base);
    }
    onMounted(() => work(load));
    function edit(skill) {
      review.value = null;
      model.value = skill ? { id:skill.id, version:skill.version, kind:skill.kind, fileName:skill.fileName, markdown:skill.draftMarkdown } :
        { kind:"Business", fileName:"", markdown:"" };
    }
    function submit() {
      work(async () => {
        await api(base,{method:"POST",body:model.value});
        model.value = null;
        await load();
        message.value = "Draft submitted for global administrator review.";
      });
    }
    function approve(skill) {
      work(async () => {
        await api(base + "/" + skill.id + "/approve?version=" + skill.version,{method:"POST"});
        review.value = null;
        await load();
        message.value = "Published " + skill.fileName + ".";
      });
    }
    return () => {
      const m = model.value, current = review.value?.skill;
      return h("section",{class:"card editor"},[
        h("h2",props.admin ? "Assistant skills and approvals" : "Skills for " + props.tree.title),
        note(props.admin ? "Global skills apply across all sites. Review submitted drafts before publishing them." :
          "Global and parent skills apply here. Your changes require global administrator approval."),
        row(button(props.admin ? "New global skill" : "New skill",() => edit(),"primary",busy.value),
          button("Refresh",() => work(load),"",busy.value),props.close && button("Close",props.close)),
        alert(error.value),message.value && h("p",{role:"status"},message.value),
        m && form(submit,[
          m.id ? h("strong",m.fileName + " · " + m.kind) :
            grid(field(m,"fileName","File name",{required:true,placeholder:"purchasing.md",maxlength:99}),
              select(m,"kind","Skill type",["Business","Technical","Security"])),
          field(m,"markdown","Instructions in Markdown",{rows:9,required:true,maxlength:16000}),
          row(save("Submit for approval",busy.value),button("Cancel",() => model.value = null))
        ]),
        current && h("section",{class:"column"},[
          h("strong",review.value.location + " · " + current.fileName + " · v" + current.version),
          current.publishedMarkdown && current.status !== "Published" && h("details",[
            h("summary","Currently published"),h("pre",{class:"page-body"},current.publishedMarkdown)]),
          h("pre",{class:"page-body"},current.draftMarkdown),
          row(props.admin && current.status !== "Published" && button("Approve and publish",() => approve(current),"primary",busy.value),
            button("Close review",() => review.value = null))
        ]),
        items.value.length ? table(["Scope","File","Type","Status","Actions"],items.value.map(item => {
          const s = item.skill;
          return [item.location,s.fileName,s.kind,s.status === "PendingApproval" ? "Pending approval" : s.status,
            row(button(s.status === "Published" ? "Read" : "Review",() => { model.value = null; review.value = item; }),
              local(s) && button("Edit",() => edit(s)))];
        })) : !busy.value && note("No skills have been created here."),
        !props.admin && h("details",[h("summary","Active instructions including inherited skills"),
          ...active.value.map(s => h("details",[h("summary",s.scope + " · " + s.fileName),h("pre",{class:"page-body"},s.publishedMarkdown)]))])
      ]);
    };
  }
};
