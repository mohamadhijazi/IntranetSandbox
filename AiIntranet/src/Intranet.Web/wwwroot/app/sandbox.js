const jobActions = new Set(["jobs.list","jobs.create","jobs.history","jobs.run","jobs.pause","jobs.resume","jobs.cancel","jobs.retry","jobs.remove"]);
const listActions = new Set(["lists.read","lists.create","lists.update","lists.publish","lists.delete"]);
const permittedActions = new Set(["catalog",...listActions,"libraries.read","libraries.upload","connectors.list","connectors.invoke", ...jobActions]);

// Keep the entire definition visible even when the browser truncates native prompts.
function confirmSchedule(app, definition) {
  if (document.querySelector("dialog.job-approval")) return false;
  const dialog = document.createElement("dialog");
  dialog.className = "card job-approval";
  dialog.setAttribute("aria-label","Review scheduled job");
  const heading = document.createElement("h2"), description = document.createElement("p");
  heading.textContent = "Review scheduled job";
  description.textContent = app.title + " wants to run this action under your account. Times are UTC.";
  const preview = document.createElement("pre");
  preview.textContent = JSON.stringify(definition, null, 2);
  const controls = document.createElement("div");
  controls.className = "toolbar";
  for (const label of ["Decline","Schedule job"]) {
    const button = document.createElement("button");
    button.className = label === "Decline" ? "button" : "button primary";
    button.textContent = label;
    button.onclick = () => dialog.close(label);
    controls.append(button);
  }
  dialog.append(heading,description,preview,controls);
  document.body.append(dialog);
  return new Promise(resolve => {
    dialog.onclose = () => {
      dialog.remove();
      resolve(dialog.returnValue === "Schedule job");
    };
    dialog.showModal();
  });
}

// The parent supplies the app URL. Only a validated job ID can become a path segment.
export async function requestAppJob(api, app, action, [arg]) {
  if (!jobActions.has(action) || app.status !== "Published") throw new Error("Published app required");
  const url = app.apiUrl + "/jobs";
  if (action === "jobs.list") return api(url);
  if (action === "jobs.create") {
    if (!arg || typeof arg !== "object" || Array.isArray(arg)) throw new Error("Job definition required");
    if (!await confirmSchedule(app, arg))
      throw new Error("Schedule declined");
    return api(url, {method:"POST", body:arg});
  }
  if (typeof arg !== "string" || !/^[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}$/i.test(arg)) throw new Error("Invalid job ID");
  const target = url + "/" + arg;
  if (action === "jobs.history") return api(target + "/history");
  const command = action.slice(5);
  const job = await api(target);
  if (!window.confirm(app.title + " wants to " + command + " your job “" + job.definition.name + "”."))
    throw new Error("Change declined");
  return command === "remove" ? api(target, {method:"DELETE"}) : api(target + "/" + command, {method:"POST"});
}

/** Runs generated app markup in an opaque origin with a narrow postMessage bridge. */
export function mountAppSandbox(host,url,request=async()=>({})){
  const frame=document.createElement("iframe");
  frame.title="Custom intranet application";
  frame.setAttribute("sandbox","allow-scripts");
  frame.referrerPolicy="no-referrer";
  frame.src=url;
  const listener=async event=>{
    if(event.origin!=="null"||event.source!==frame.contentWindow||event.data?.type!=="intranet-sdk")return;
    const {id,action,args}=event.data;
    if(typeof id!=="string"||!permittedActions.has(action)){event.source.postMessage({replyTo:id,error:true},"*");return}
    try{const result=await request(action,Array.isArray(args)?args:[]);event.source.postMessage({replyTo:id,result},"*")}
    catch{event.source.postMessage({replyTo:id,error:true},"*")}
  };
  addEventListener("message",listener);host.replaceChildren(frame);
  return()=>{removeEventListener("message",listener);document.querySelector("dialog.job-approval")?.close();frame.remove()};
}

/** Adds a localStorage-only SDK to a business app export; this is never used by the portal itself. */
export function createOfflineMockupHtml(appId,appHtml,seed=[]){
  const key=`intranet_mockup_${String(appId).replace(/[^a-zA-Z0-9_-]/g,"")}`;
  const sdk=`<script>(()=>{const k=${JSON.stringify(key)};let rows;try{rows=JSON.parse(localStorage.getItem(k)||'null')||${JSON.stringify(seed)}}catch{rows=${JSON.stringify(seed)}};const save=()=>localStorage.setItem(k,JSON.stringify(rows));window.IntranetApp={lists:{getItems:async()=>structuredClone(rows),createItem:async value=>{const item={id:crypto.randomUUID(),...value};rows.push(item);save();return item},updateItem:async(id,value)=>{rows=rows.map(x=>x.id===id?{...x,...value}:x);save();return rows.find(x=>x.id===id)},deleteItem:async id=>{rows=rows.filter(x=>x.id!==id);save()}}}})();<\/script>`;
  const body=String(appHtml).replace(/<script\b/i,`${sdk}<script`);
  const html=body.includes("<html")?body:`<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"></head><body>${body}</body></html>`;
  return html.replace(/<head([^>]*)>/i,"<head$1><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src data: blob:; connect-src 'self'; form-action 'none'\">");
}
