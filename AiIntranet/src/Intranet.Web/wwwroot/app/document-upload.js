import { h, ref, computed } from "vue";
import { uploadFiles } from "./api.js";
import { editor, serialize } from "./columns.js";
import { tr, locale } from "./i18n.js";
import { form, row, grid, button, note, alert } from "./ui.js";

const labels = { pending:"Waiting", sending:"Uploading…", done:"Draft saved", failed:"Failed" };
const problems = {
  BLOCKED_FILE_EXTENSION:"This file type is blocked.", EXTENSION_NOT_ALLOWED:"This file type is not allowed.",
  UPLOAD_CONFLICT:"A document with this name may already exist.", FORBIDDEN:"Access denied",
  QUOTA_EXCEEDED:"The library quota was exceeded.", FILE_SIZE_INVALID:"The file exceeds the upload limit.",
  MALWARE_DETECTED:"The file was rejected by malware scanning.", UPLOAD_FAILED:"Upload failed"
};

// Keep headroom for multipart headers and metadata under the 128 MiB request limit.
function* batches(entries) {
  let batch = [], bytes = 0;
  for (const entry of entries) {
    if (batch.length && (batch.length === 50 || bytes + entry.file.size > 120 * 1024 * 1024)) {
      yield batch;
      batch = []; bytes = 0;
    }
    batch.push(entry);
    bytes += entry.file.size;
  }
  if (batch.length) yield batch;
}

export const DocumentUpload = {
  props:["url","folder","fields","options","close"],
  setup(props) {
    const entries = ref([]), shared = ref({}), busy = ref(false), progress = ref(0);
    const error = ref(""), dragging = ref(false);
    const saved = computed(() => entries.value.filter(entry => entry.state === "done").length);
    const pending = computed(() => entries.value.filter(entry => entry.state !== "done"));
    function add(files) {
      if (busy.value) return;
      error.value = "";
      const names = new Set(entries.value.map(entry => entry.file.name.toLowerCase()));
      for (const file of files) {
        const name = file.name.toLowerCase();
        if (names.has(name)) { error.value = tr("Duplicate file names were skipped."); continue; }
        names.add(name);
        entries.value.push({ file, state:"pending", values:null, message:"" });
      }
    }
    function controls(model) {
      return grid(...props.fields.map(field => editor(field,model,props.options)));
    }
    async function submit() {
      if (busy.value || !pending.value.length) return;
      busy.value = true;
      error.value = "";
      progress.value = 0;
      try {
        const queue = pending.value.map(entry => ({
          entry, file:entry.file, metadata:serialize(props.fields,entry.values ?? shared.value)
        }));
        let processed = 0;
        for (const batch of batches(queue)) {
          for (const {entry} of batch) { entry.state = "sending"; entry.message = ""; }
          try {
            const result = await uploadFiles(props.url, batch, props.folder, percent => {
              progress.value = Math.round((processed * 100 + percent * batch.length) / queue.length);
            });
            for (const [index,{entry}] of batch.entries()) {
              const outcome = result.results[index];
              entry.state = outcome.status === 201 ? "done" : "failed";
              if (entry.state === "failed")
                entry.message = tr(problems[outcome.code] || outcome.detail || "Upload failed");
            }
          } catch (e) {
            for (const {entry} of batch) if (entry.state === "sending") {
              entry.state = "failed";
              entry.message = tr(e.message);
            }
            break;
          }
          processed += batch.length;
        }
      } catch (e) { error.value = e.message; }
      finally { busy.value = false; }
    }
    function fileRow(entry) {
      const active = entry.state !== "done" && !busy.value;
      return h("li",{key:entry.file.name},[
        row(h("bdi",{class:"file-name"},entry.file.name),
          h("small",new Intl.NumberFormat(locale.value,{style:"unit",unit:"kilobyte",maximumFractionDigits:1}).format(entry.file.size / 1024)),
          h("span",{class:entry.state === "done" ? "status" : "muted"},tr(labels[entry.state])),
          active && button(tr("Remove"),() => entries.value.splice(entries.value.indexOf(entry),1),"danger")),
        alert(entry.message),
        active && props.fields.length > 0 && button(tr(entry.values ? "Use shared metadata" : "Edit metadata"),
          () => entry.values = entry.values ? null : {...shared.value},"quiet"),
        entry.values && entry.state !== "done" && controls(entry.values)
      ]);
    }
    return () => form(submit,[
      h("h2",tr("Upload documents")),
      h("div",[tr("Destination")," ",h("bdi",{dir:"ltr"},props.folder)]),
      h("fieldset",{class:"upload-fields",disabled:busy.value},[
        h("label",{class:["file-drop",{dragging:dragging.value}],
          onDragover:event => { event.preventDefault(); dragging.value = true; },
          onDragleave:() => dragging.value = false,
          onDrop:event => { event.preventDefault(); dragging.value = false; add(event.dataTransfer.files); }
        },[
          h("input",{type:"file",multiple:true,class:"visually-hidden",onChange:event => {
            add(event.target.files); event.target.value = "";
          }}),
          h("span",{class:"button"},tr("Choose files")),tr("or drop documents here")
        ]),
        props.fields.length > 0 && pending.value.some(entry => !entry.values) && h("div",[
          h("h3",tr("Shared metadata")),note(tr("Applies to all files unless you edit their metadata separately.")),controls(shared.value)
        ]),
        entries.value.length > 0 && h("ul",{class:"file-queue"},entries.value.map(fileRow))
      ]),
      busy.value && h("progress",{value:progress.value,max:100,"aria-label":tr("Upload progress")}),
      h("p",{role:"status"},entries.value.length ? tr("{saved} of {total} drafts saved",{saved:saved.value,total:entries.value.length})
        : tr("Choose one or more documents to save as drafts.")),
      alert(error.value),
      row(pending.value.length > 0 && h("button",{type:"submit",class:"button primary",disabled:busy.value},
        tr(busy.value ? "Uploading…" : entries.value.some(entry => entry.state === "failed") ? "Retry unsaved files" : "Upload drafts")),
        button(tr(saved.value ? "Done" : "Cancel"),() => props.close(saved.value > 0),"",busy.value))
    ]);
  }
};
