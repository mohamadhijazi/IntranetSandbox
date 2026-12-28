import { h, onMounted, ref } from "vue";
import { api } from "./api.js";
import { alert, button, check, field, form, note, row, save, select, titleCase } from "./ui.js";

export const Access = {
  props: ["tree","url","close"],
  setup(props) {
    const acl = ref(), people = ref([]), groups = ref([]), error = ref(""), busy = ref(false);
    const grant = ref({type:"Group"}), member = ref({}), group = ref({type:"CustomUserGroup"});
    const root = props.tree.apiUrl, url = props.url + "/permissions";
    const choices = type => type === "User" ? people.value.map(u => [u.id,u.userName]) : groups.value.map(g => [g.id,g.name]);
    async function run(work) {
      busy.value = true;
      error.value = "";
      try { await work(); } catch(e) { error.value = e.message; }
      finally { busy.value = false; }
    }
    const refresh = async () => groups.value = await api(root + "/groups");
    onMounted(() => run(async () => {
      people.value = await api(root + "/people");
      await refresh();
      acl.value = await api(url);
    }));
    const submit = () => run(async () => {
      await api(url, { method:"PUT", body:{inherit:acl.value.inherited,entries:acl.value.entries} });
      props.close(true);
    });
    function addGrant() {
      const {id, type} = grant.value;
      if (!id || acl.value.entries.some(e => e.principalId === id)) return;
      acl.value.entries.push({ principalId:id, principalType:type, mask:1 });
      grant.value.id = "";
    }
    function changeMember(id, userId, method) {
      return run(async () => {
        await api(root + "/groups/" + id + "/members/" + userId, {method});
        member.value = {};
        await refresh();
      });
    }
    function memberships() {
      return h("details", [
        h("summary", "Site groups and members"),
        row(field(group.value,"name","New group"),select(group.value,"type","Type",
          ["CustomUserGroup","NamedRole","SubsiteGroup","OrgUnit","EmailGroup"],null,false),
          button("Create group", () => run(async () => {
            await api(root + "/groups",{method:"POST",body:group.value});
            group.value.name = "";
            await refresh();
          }),"",!group.value.name || busy.value)),
        ...groups.value.map(g => h("details", { key:g.id }, [
          h("summary",g.name + " · " + g.members.length),
          ...g.members.map(id => row(people.value.find(u => u.id === id)?.userName || id,
            button("Remove",() => changeMember(g.id,id,"DELETE"),"quiet",busy.value))),
          row(select(member.value,g.id,"Account",choices("User").filter(([id]) => !g.members.includes(id)),null,false),
            button("Add member",() => changeMember(g.id,member.value[g.id],"PUT"),"",!member.value[g.id] || busy.value))
        ]))
      ]);
    }
    return () => {
      const a = acl.value;
      if (!a) return row(alert(error.value) || note("Loading access…"),button("Close",() => props.close()));
      return form(submit, [
        h("h2","Permissions"),
        a.parentId && check(a,"inherited","Inherit permissions from parent"),
        a.inherited && note("The grants below come from the parent. Turn off inheritance to customize them here."),
        ...a.entries.map((entry,i) => h("div",{class:"grant",key:entry.principalId},[
          row(h("strong",choices(entry.principalType).find(([id]) => id === entry.principalId)?.[1] ?? entry.principalId),
            h("span",{class:"muted"},entry.principalType),
            h("select",{"aria-label":"Permission level",disabled:a.inherited,value:String(entry.mask),
              onChange:e => entry.mask = Number(e.target.value)},[
              !a.levels.some(l => l.mask === entry.mask) && h("option",{value:entry.mask,disabled:true},"Custom"),
              ...a.levels.map(level => h("option",{value:level.mask},level.name))]),
            !a.inherited && button("Remove",() => a.entries.splice(i,1),"quiet")),
          h("details",[h("summary","Individual permissions"),row(...a.actions.map(action =>
            h("label",{class:"check"},[h("input",{type:"checkbox",disabled:a.inherited,checked:!!(entry.mask & action.mask),
              onChange:() => entry.mask ^= action.mask}), titleCase(action.name)])))])
        ])),
        !a.inherited && row(select(grant.value,"type","Grant to",["Group","User"],() => grant.value.id = "",false),
          select(grant.value,"id","Principal",choices(grant.value.type),null,false),button("Add grant",addGrant,"",!grant.value.id)),
        a.manageGroups && memberships(),
        alert(error.value), row(save("Save permissions",busy.value),button("Close",() => props.close()))
      ]);
    };
  }
};
