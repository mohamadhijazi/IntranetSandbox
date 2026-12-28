import { h } from "vue";

const text = value => value == null ? "" : typeof value === "string" ? value : JSON.stringify(value);

export function makeFieldControl(field, initial = undefined) {
  const type = field.type;
  const value = initial ?? field.defaultValue ?? "";
  const common = { name: field.internalName, required: field.isRequired, "aria-label": field.internalName };
  if (type === "Boolean") return h("input", { ...common, type: "checkbox", checked: value === true || value === "true" });
  if (type === "MultiLineText" || type === "RichText" || type === "JsonBlock") return h("textarea", { ...common, rows: 4, value: typeof value === "string" ? value : text(value), placeholder: type === "JsonBlock" ? "Enter valid JSON" : "" });
  if (type === "Choice" || type === "MultiChoice") {
    let choices = []; try { choices = JSON.parse(field.allowedChoicesJson || "[]"); } catch { }
    return h("select", { ...common, multiple: type === "MultiChoice", value: type === "MultiChoice" && Array.isArray(value) ? value : text(value) }, [h("option", { value: "" }, "Select…"), ...choices.map(choice => h("option", { value: choice }, choice))]);
  }
  const inputType = type === "Number" ? "number" : type === "Date" ? "date" : type === "DateTime" ? "datetime-local" : "text";
  return h("input", { ...common, type: inputType, value, min: field.min, max: field.max, maxlength: field.maxLength });
}

export default { makeFieldControl };
