import { h, ref, onMounted, onBeforeUnmount } from "vue";
import { api } from "./api.js";
import { alert, button, field, form, grid, note, row, save, select, split, table, titleCase } from "./ui.js";
import { editor, optionsFor, serialize } from "./columns.js";

const actions = {
  SendEmailNotification:"Email notification", CreateListItem:"Create list draft",
  UpdateListItem:"Update list draft", RunApprovedAiPrompt:"AI prompt for approval",
  InvokeConnector:"Connector operation for approval"
};
const time = value => value ? new Date(value).toISOString().replace("T"," ").slice(0,19) : "—";
const schedule = d => d.cron || (d.intervalMinutes ? "Every " + d.intervalMinutes + " min" : "Once");

export const Jobs = {
  props:["tree","providers","admin","close"],
  setup(props) {
    const url = props.admin ? "/api/v1/admin/jobs" : props.tree.apiUrl + "/jobs";
    const jobs = ref([]), selected = ref(""), runs = ref([]), model = ref(null);
    const fields = ref([]), options = ref({}), isAdmin = ref(false), poll = ref(), connectors = ref([]);
    const busy = ref(false), error = ref(""), status = ref("");
    let timer;
    async function work(task) {
      if (busy.value) return;
      busy.value = true;
      error.value = status.value = "";
      try { await task(); } catch (e) { error.value = e.message; }
      finally { busy.value = false; }
    }
    async function refresh() {
      jobs.value = await api(url);
      if (props.admin) poll.value = await api(url + "/status");
      if (!jobs.value.some(j => j.id === selected.value)) selected.value = "";
      if (selected.value) runs.value = await api(url + "/" + selected.value + "/history");
    }
    onMounted(() => {
      work(async () => {
        await refresh();
        if (!props.admin) {
          isAdmin.value = (await api("/api/v1/auth/me")).roles.includes("GlobalAdmin");
          connectors.value = await api(props.tree.apiUrl + "/connectors");
        }
      });
      timer = setInterval(() => {
        if (!document.hidden && !model.value && !error.value && jobs.value.some(j => j.running || j.queuedTrigger || j.state === "Enabled" && Date.parse(j.nextRunUtc) <= Date.now()))
          work(refresh);
      }, 5000);
    });
    onBeforeUnmount(() => clearInterval(timer));

    function create() {
      fields.value = [];
      model.value = { name:"", timing:"Cron", cron:"0 9 * * MON-FRI", intervalMinutes:60,
        action:"SendEmailNotification", values:{}, connectorInput:"{}" };
    }
    function chooseList(id) {
      fields.value = [];
      model.value.values = {};
      if (!id) return;
      work(async () => {
        const list = props.tree.lists.find(l => l.id === id);
        const schema = await api(list.apiUrl);
        options.value = await optionsFor(schema.fields, props.tree);
        fields.value = schema.fields;
      });
    }
    function submit() {
      work(async () => {
        const m = model.value;
        const body = {name:m.name, action:m.action};
        if (m.timing === "Cron") body.cron = m.cron;
        else if (m.timing === "Interval") body.intervalMinutes = m.intervalMinutes;
        else body.runAtUtc = new Date(m.once + "Z").toISOString();
        if (m.action === "SendEmailNotification") {
          Object.assign(body,{subject:m.subject, body:m.body, recipients:split(m.recipients)});
        } else if (m.action === "RunApprovedAiPrompt") {
          Object.assign(body,{provider:m.provider, model:m.model, prompt:m.prompt});
        } else if (m.action === "InvokeConnector") {
          const connectorInput = JSON.parse(m.connectorInput);
          if (!connectorInput || typeof connectorInput !== "object" || Array.isArray(connectorInput))
            throw new Error("Connector input must be a JSON object.");
          Object.assign(body,{connectorId:m.connectorId, connectorOperation:m.connectorOperation, connectorInput});
        } else {
          body.listId = m.listId;
          body.fields = serialize(fields.value, m.values);
          if (m.action === "UpdateListItem") body.itemId = m.itemId;
        }
        const job = await api(url,{method:"POST",body});
        model.value = null;
        status.value = job.state === "PendingApproval" ? "Submitted for administrator approval." : "Job scheduled.";
        await refresh();
      });
    }
    function creator(m) {
      const update = m.action === "UpdateListItem";
      const models = props.providers.find(p => p.id === m.provider)?.models || [];
      const operations = connectors.value.find(c => c.id === m.connectorId)?.operations || [];
      return form(submit,[
        h("h3","New scheduled job"),
        grid(field(m,"name","Job name",{required:true,maxlength:120}),
          select(m,"timing","Schedule",["Cron","Interval","Once"]),
          m.timing === "Cron" ? field(m,"cron","Cron expression (UTC)",{required:true,maxlength:128}) :
          m.timing === "Interval" ? field(m,"intervalMinutes","Minutes between runs",{type:"number",min:1,max:525600,required:true}) :
          field(m,"once","Run once (UTC)",{type:"datetime-local",required:true})),
        m.timing === "Cron" && note("Minute, hour, day of month, month, day of week. Use 0 9 * * MON-FRI for weekdays at 09:00 UTC."),
        select(m,"action","Action",Object.entries(actions)),
        m.action === "SendEmailNotification" ? [
          isAdmin.value && field(m,"recipients","Email addresses, separated by commas",{placeholder:"Leave blank to email yourself"}),
          note("Delivery uses the site mail queue. Your account needs an email address for personal reminders."),
          field(m,"subject","Subject",{required:true,maxlength:256}), field(m,"body","Message",{rows:4,required:true,maxlength:20000})
        ] : m.action === "RunApprovedAiPrompt" ? [
          note("A global administrator must review and approve the prompt before it runs. Your AI quota applies."),
          props.providers.length ? grid(select(m,"provider","Provider",props.providers.map(p=>[p.id,p.id]),()=>m.model=""),
            models.length ? select(m,"model","Model",models.map(id=>[id,id])) : field(m,"model","Model",{required:true})) :
            note("Ask an administrator to enable an AI provider."),
          field(m,"prompt","Prompt",{rows:5,required:true,maxlength:16000})
        ] : m.action === "InvokeConnector" ? [
          note("A global administrator must approve this schedule. The connector must stay enabled and accessible to you at every run."),
          connectors.value.length ? grid(
            select(m,"connectorId","Connector",connectors.value.map(c => [c.id,c.name]), () => m.connectorOperation=""),
            select(m,"connectorOperation","Operation",operations.map(o => [o.name,o.name]))) :
            note("Ask an administrator to enable a connector at this site."),
          field(m,"connectorInput","Input JSON",{rows:8,required:true})
        ] : [
          grid(select(m,"listId","List",props.tree.lists.map(l=>[l.id,l.title]),chooseList),
            update && field(m,"itemId","Item ID",{required:true})),
          note(update ? "Fill only the fields to change. Each run saves a draft." : "Each run saves a new draft for review."),
          grid(...fields.value.map(f=>editor(update ? {...f,isRequired:false} : f,m.values,options.value)))
        ],
        alert(error.value),
        row(save("Schedule job",busy.value || (m.action === "RunApprovedAiPrompt" && !props.providers.length) ||
          (m.action === "InvokeConnector" && !connectors.value.length)),
          button("Cancel",()=>{ model.value=null; error.value=""; },"",busy.value))
      ]);
    }
    function change(j, command) {
      if (command === "delete" && !window.confirm("Delete this schedule and its run history?")) return;
      if (command === "approve" && !window.confirm("Approve this action and its schedule?\n\n" +
          JSON.stringify(j.definition,null,2))) return;
      work(async () => {
        const target = url + "/" + j.id;
        await api(command === "delete" ? target : target + "/" + command, {method:command === "delete" ? "DELETE" : "POST"});
        await refresh();
      });
    }
    function controls(j) {
      const enabled = j.state === "Enabled", active = j.running || j.queuedTrigger;
      const cmd = (name,label) => button(label || titleCase(name),()=>change(j,name),"",busy.value);
      return row(button(selected.value === j.id ? "Hide" : "Details",()=>work(async ()=>{
        selected.value = selected.value === j.id ? "" : j.id;
        runs.value = [];
        await refresh();
      }),"",busy.value),
        enabled && !active && cmd("run","Run now"),
        active && !j.cancelRequested && cmd("cancel"),
        enabled && cmd("pause"), j.state === "Paused" && cmd("resume"),
        !active && j.lastStatus === "Failed" && (enabled || j.state === "Completed") && cmd("retry"),
        props.admin && (j.state === "PendingApproval" ? selected.value === j.id && cmd("approve") :
          j.state === "Disabled" ? cmd("enable") : cmd("disable")),
        !j.running && cmd("delete","Delete"));
    }
    return () => {
      const current = jobs.value.find(j=>j.id === selected.value);
      return h("section",{class:"card"},[
        row(h("h2",props.admin ? "Scheduled jobs across sites" : "Scheduled jobs"),
          !props.admin && props.tree.permissions.includes("Create") && !model.value && button("New job",create,"primary",busy.value),
          button("Refresh",()=>work(refresh),"",busy.value), props.close && button("Back to site",props.close)),
        note(props.admin ? "Create jobs from a site. Open Details to review a pending action before approval." :
          "Jobs run with your current permissions. All times are UTC."),
        poll.value && note("Configured mode " + poll.value.configuredMode + " · Last scheduler check " +
          (poll.value.lastPollUtc ? time(poll.value.lastPollUtc) + " UTC (" + poll.value.lastWorkerMode + ")" : "pending")),
        poll.value && !poll.value.recent && alert("No scheduler check recorded in the last two minutes. Refresh after startup or check the worker process."),
        model.value ? creator(model.value) : alert(error.value),
        status.value && h("p",{role:"status"},status.value),
        jobs.value.length ? table(["Name","Action","Schedule","Next run (UTC)","State","Last run","Controls"],jobs.value.map(j=>[
          j.definition.name,actions[j.definition.action],schedule(j.definition),j.state === "Enabled" ? time(j.nextRunUtc) : "—",
          j.cancelRequested ? "Cancelling" : j.running ? "Running" : j.queuedTrigger ? "Queued" : titleCase(j.state),
          j.lastStatus || "—",controls(j)
        ])) : !busy.value && note("No scheduled jobs yet."),
        current && h("article",[
          h("h3",current.definition.name),
          props.admin && note("Site " + current.siteId + " · Creator " + current.createdByUserId),
          current.appId && note("Created in app " + current.appId),
          h("pre",{class:"page-body"},JSON.stringify(current.definition,(k,v)=>v === null ? undefined : v,2)),
          h("h3","Run history"),
          runs.value.length ? table(["Started (UTC)","Trigger","Result","Details"],runs.value.map(r=>[
            time(r.startedUtc),r.trigger,r.status,h("span",{class:"page-body"},r.message)
          ])) : note("No finished runs yet.")
        ])
      ]);
    };
  }
};
