import { h } from "vue";
import { api } from "./api.js";
import { button, check, control, field, grid, note, row, select, split, titleCase } from "./ui.js";

const indexable = ["SingleLineText","Number","Slug","Choice","Boolean","Date","DateTime","PeoplePicker","GroupPicker","Lookup"];
export const label = f => f.label || titleCase(f.internalName);
export function columns(fields, types, tree, editing = false) {
  return h("section", { class: "columns" }, [
    row(h("h3", "Columns"), button("+ Add column", () => fields.push({ type: "SingleLineText", internalName: "" }))),
    !fields.length && note(editing ? "No columns. Add a column to collect values." : "Add fields for this collection. A list without fields starts with a Title column."),
    ...fields.map((f,i) => {
      const t = f.type;
      return h("fieldset", { class: "column" }, [
        h("legend", "Column " + (i + 1)),
        grid(field(f, "internalName", "API key", { readonly:!!f.id, pattern: "[A-Za-z_][A-Za-z_0-9]{0,62}", required: true, placeholder: "ProjectName" }),
          field(f,"label","Display label", { placeholder: "Project name" }),
          f.id ? control("Type",h("input",{readonly:true,value:titleCase(t)})) : select(f, "type","Type",types.types, type => {
            fields[i] = { type, internalName: f.internalName, label: f.label };
          })),
        grid(
          ["SingleLineText","MultiLineText"].includes(t) && field(f,"minLength","Minimum length",{type:"number",min:0}),
          ["SingleLineText","MultiLineText"].includes(t) && field(f,"maxLength","Maximum length",{type:"number",min:1}),
          ["SingleLineText","MultiLineText"].includes(t) && field(f,"regexPattern","Validation pattern"),
          t === "Number" && select(f,"numberSubtype","Number format",types.numbers),
          t === "Number" && field(f,"min","Minimum",{type:"number",step:"any"}),
          t === "Number" && field(f,"max","Maximum",{type:"number",step:"any"}),
          f.numberSubtype === "Currency" && field(f,"currencyCode","Currency",{maxlength:3,placeholder:"SAR",required:true}),
          t === "RichText" && select(f,"richTextOutputFormat","Format",types.formats),
          ["Choice","MultiChoice"].includes(t) && field(f,"choices","Choices, one per line",{rows:3,required:true}),
          ["Lookup","MultiLookup"].includes(t) && select(f,"targetListId","Source list",tree.lists.map(l => [l.id,l.title])),
          ["Lookup","MultiLookup"].includes(t) && field(f,"displayField","Display field key",{placeholder:"First column"}),
          t === "JsonBlock" && field(f,"jsonSchema","JSON schema",{rows:3}),
          t === "Computed" ? field(f,"computedExpression","Formula using earlier columns",{required:true,placeholder:"upper(Title)"}) :
            field(f,"defaultValue","Default value",{placeholder:"Use JSON for structured values"})),
        row(t !== "Computed" && check(f,"isRequired","Required"),
          indexable.includes(t) && check(f,"isUnique","Unique"),
          indexable.includes(t) && check(f,"isIndexed","Indexed"),
          t === "Slug" && check(f,"generateSlugWhenBlank","Generate from Title"),
          button("Remove",() => fields.splice(i,1),"quiet"))
      ]);
    })
  ]);
}

export function schema(fields) {
  return fields.map(({ choices, ...field }) => {
    if (choices) field.allowedChoicesJson = JSON.stringify(split(choices));
    return Object.fromEntries(Object.entries(field).filter(([_,v]) => v !== ""));
  });
}

export async function optionsFor(fields, tree) {
  const choices = {};
  for (const f of fields) {
    const key = f.internalName;
    switch (f.type) {
      case "Choice": case "MultiChoice":
        choices[key] = JSON.parse(f.allowedChoicesJson).map(s => [s,s]);
        break;
      case "Lookup": case "MultiLookup": {
        const list = tree.lists.find(l => l.id === f.targetListId);
        choices[key] = list ? (await api(list.apiUrl + "/items?take=500")).map(r => [r.id,String(r.fields[f.displayField] ?? r.id)]) : [];
        break;
      }
      case "PeoplePicker": case "GroupPicker":
        choices[key] = (await api(tree.apiUrl + (f.type === "PeoplePicker" ? "/people" : "/groups"))).map(p => [p.id,p.userName || p.name]);
        break;
      case "MediaReference":
        choices[key] = [];
        for (const lib of tree.libraries) {
          for (const item of await api(lib.apiUrl + "/items?take=500"))
            choices[key].push([JSON.stringify({libraryId:lib.id,itemId:item.id}), lib.title + " / " + item.fileName]);
        }
        break;
    }
  }
  return choices;
}

export function editValues(fields, data) {
  const values = {};
  for (const f of fields) {
    const key = f.internalName;
    let value = data?.[key];
    if (value == null) continue;
    if (f.type === "DateTime") {
      const date = new Date(value);
      value = new Date(date.getTime() - date.getTimezoneOffset()*60000).toISOString().slice(0,19);
    }
    if (f.type === "Hyperlink") value = value.url;
    if (f.type === "Taxonomy") value = value.join(", ");
    if (f.type === "JsonBlock") value = JSON.stringify(value,null,2);
    if (f.type === "MediaReference") value = JSON.stringify({ libraryId:value.libraryId, itemId:value.itemId });
    if (f.type === "Boolean") value = String(value);
    values[key] = value;
  }
  return values;
}

export function serialize(fields, data) {
  const values = {};
  for (const f of fields) {
    const key = f.internalName;
    let value = data[key];
    if (f.type === "Computed" || value == null || value === "") continue;
    if (f.type === "Boolean") value = value === "true";
    if (f.type === "Hyperlink") value = { url:value };
    if (f.type === "Taxonomy") value = split(value);
    if (f.type === "DateTime") value = new Date(value).toISOString();
    if (["JsonBlock","MediaReference"].includes(f.type)) {
      try { value = JSON.parse(value); }
      catch { throw new Error("Check the JSON in " + label(f)); }
    }
    values[key] = value;
  }
  return values;
}

export function editor(f, model, options) {
  const key = f.internalName, title = label(f), t = f.type;
  const required = f.isRequired && !f.defaultValue && !f.generateSlugWhenBlank;
  if (t === "Computed") return note(title + " is calculated when you save.");
  if (t === "Boolean") return select(model,key,title,[["true","Yes"],["false","No"]],null,required);
  if (["MultiLookup","MultiChoice"].includes(t)) return control(title, h("select", {
    multiple:true, required, onChange:e => model[key] = Array.from(e.target.selectedOptions,o => o.value)
  }, (options[key] || []).map(([id,name]) => h("option",{value:id,selected:model[key]?.includes(id)},name))));
  if (options[key]) return select(model,key,title,options[key],null,required);
  const type = { Number:"number", Date:"date", DateTime:"datetime-local" }[t] || "text";
  const rows = ["MultiLineText","JsonBlock","RichText"].includes(t) ? 5 : undefined;
  const hint = t === "Taxonomy" ? "Comma-separated tags" : t === "RichText" ? f.richTextOutputFormat : f.defaultValue;
  return field(model,key,title,{type,required,rows,placeholder:hint,min:f.min,max:f.max,maxlength:f.maxLength,
    step: t === "DateTime" || f.numberSubtype === "Integer" ? 1 : "any" });
}

export function display(value) {
  if (value == null) return "—";
  if (typeof value === "boolean") return value ? "Yes" : "No";
  if (Array.isArray(value)) return value.map(display).join(", ");
  if (typeof value === "object") return String(value.display ?? value.displayValue ?? value.title ?? value.url ?? value.name ?? JSON.stringify(value));
  return String(value);
}
